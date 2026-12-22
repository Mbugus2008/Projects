# deploy-main.ps1 — publish + side-by-side deploy of the dashboard to main.trimline.co.ke
# Usage: .\deploy-main.ps1 [-KeepVersions 3]
param([int]$KeepVersions = 3)

$ErrorActionPreference = 'Stop'
$root     = 'd:\Projects\Matatu Dashboard'
$server   = 'main.trimline.co.ke'
$siteName = 'EmbakasiDashboard'
$appRoot  = 'C:\Services\Matatu'
$zip      = Join-Path $env:TEMP 'embakasi-dashboard.zip'

Set-Location $root
'dotnet publish...'
dotnet publish 'Matatu Dashboard.csproj' -c Release -o publish --nologo -v q | Out-Null

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$root\publish\*" -DestinationPath $zip -Force
'zip {0:N2} MB' -f ((Get-Item $zip).Length / 1MB)

$stamp  = Get-Date -Format 'yyyyMMdd-HHmmss'
$target = "$appRoot\EmbakasiDashboard.$stamp"

$cred = [pscredential]::new('Administrator', (ConvertTo-SecureString 'Touran2018' -AsPlainText -Force))
$opt  = New-PSSessionOption -SkipCACheck -SkipCNCheck -SkipRevocationCheck
$s = New-PSSession -ComputerName $server -Credential $cred -UseSSL -Authentication Negotiate -SessionOption $opt
try {
    Invoke-Command -Session $s -ScriptBlock { Remove-Item 'C:\Services\Matatu\embakasi-dashboard.zip' -Force -ErrorAction SilentlyContinue } | Out-Null
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Copy-Item -Path $zip -Destination "$appRoot\embakasi-dashboard.zip" -ToSession $s
    'transferred in {0:N1}s' -f $sw.Elapsed.TotalSeconds

    Invoke-Command -Session $s -ArgumentList $target, $siteName, $appRoot, $KeepVersions -ScriptBlock {
        param($target, $siteName, $appRoot, $keep)
        $ErrorActionPreference = 'Stop'
        Import-Module WebAdministration

        New-Item -ItemType Directory -Path $target -Force | Out-Null
        Expand-Archive -Path "$appRoot\embakasi-dashboard.zip" -DestinationPath $target -Force
        Remove-Item "$appRoot\embakasi-dashboard.zip" -Force

        # main reaches its own BC over loopback
        $cfgPath = Join-Path $target 'appsettings.json'
        $cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json
        $cfg.Embakasi.BaseUrl = "https://main.trimline.co.ke:1168/EmbaShuttleService/ODataV4/Company('Embakasi Shuttle')"
        ($cfg | ConvertTo-Json -Depth 12) | Set-Content $cfgPath -Encoding UTF8

        icacls $target /grant 'IIS_IUSRS:(OI)(CI)RX' /T /Q | Out-Null

        Set-ItemProperty "IIS:\Sites\$siteName" -Name physicalPath -Value $target
        Restart-WebItem "IIS:\AppPools\$siteName" -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 3
        Start-WebItem "IIS:\AppPools\$siteName" -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 5

        'site path: ' + (Get-Website -Name $siteName).PhysicalPath
        'pool     : ' + (Get-WebAppPoolState -Name $siteName).Value

        $current = (Get-Website -Name $siteName).PhysicalPath
        Get-ChildItem $appRoot -Directory -Filter 'EmbakasiDashboard.*' |
            Sort-Object LastWriteTime -Descending | Select-Object -Skip $keep |
            Where-Object { $_.FullName -ne $current } |
            ForEach-Object { Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue; 'pruned ' + $_.Name }

        try {
            $r = Invoke-WebRequest -Uri 'https://localhost/embakasi/today' -Headers @{ Host = 'embakasishuttle.trimline.co.ke' } -UseBasicParsing -TimeoutSec 120
            "local HTTPS $($r.StatusCode)"
        } catch { 'local probe: ' + $_.Exception.Message }
    } | Out-String -Width 140
} finally { Remove-PSSession $s }

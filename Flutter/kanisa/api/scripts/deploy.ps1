<#
.SYNOPSIS
    Publishes KanisaApi and deploys it to main.trimline.co.ke (IIS site "Kanisa").

.DESCRIPTION
    Publishes in Release, zips the output, copies it over WinRM and swaps the files in
    C:\Services\Kanisa. The app pool is stopped first because the running app locks
    KanisaApi.dll (an in-place extract fails with "Access to the path ... is denied").

    The server credential is prompted for — nothing is stored.

.EXAMPLE
    .\scripts\deploy.ps1
    .\scripts\deploy.ps1 -SkipPublish      # redeploy the existing publish folder

.NOTES
    Target: https://kanisa.trimline.co.ke
    Server: NS3164514 (51.89.234.110), IIS site id 13, app pool "Kanisa".
#>
[CmdletBinding()]
param(
    [string] $ComputerName = 'main.trimline.co.ke',
    [string] $RemotePath = 'C:\Services\Kanisa',
    [string] $SiteName = 'Kanisa',
    [string] $ProjectPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'KanisaApi.csproj'),
    # DPAPI-encrypted PSCredential (Export-Clixml). Only this Windows user on this machine can decrypt it.
    [string] $CredentialPath = (Join-Path $env:USERPROFILE '.kanisa-deploy.cred'),
    [switch] $SaveCredential,
    [switch] $SkipPublish
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$projectRoot = Split-Path -Parent $ProjectPath
$publishDir = Join-Path $projectRoot 'publish'
$zipPath = Join-Path $projectRoot 'kanisa-api.zip'
$remoteZip = 'C:\Services\kanisa-api.zip'

if (-not $SkipPublish) {
    Write-Host "Publishing $ProjectPath ..."
    dotnet publish $ProjectPath -c Release -o $publishDir --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
}

if (-not (Test-Path $publishDir)) { throw "Publish folder not found: $publishDir" }

if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath
Write-Host ("Package: $zipPath ({0:N1} KB)" -f ((Get-Item $zipPath).Length / 1KB))

if (Test-Path $CredentialPath) {
    Write-Host "Using saved credential: $CredentialPath"
    $cred = Import-Clixml $CredentialPath
}
else {
    $cred = Get-Credential -UserName "$ComputerName\Administrator" -Message "Password for $ComputerName\Administrator"

    if ($SaveCredential) {
        # DPAPI: the file is useless on another machine or to another Windows account.
        $cred | Export-Clixml $CredentialPath
        Write-Host "Credential saved (DPAPI-encrypted) to $CredentialPath"
    }
}

$options = New-PSSessionOption -SkipCACheck -SkipCNCheck -SkipRevocationCheck -OperationTimeout 180000 -OpenTimeout 180000
$session = New-PSSession -ComputerName $ComputerName -Port 5986 -UseSSL -Credential $cred -Authentication Negotiate -SessionOption $options

try {
    Write-Host "Copying package to $ComputerName ..."
    Copy-Item -Path $zipPath -Destination $remoteZip -ToSession $session

    $result = Invoke-Command -Session $session -ArgumentList $RemotePath, $SiteName -ScriptBlock {
        param ($RemotePath, $SiteName)

        Import-Module WebAdministration

        $localSettings = Join-Path $RemotePath 'appsettings.Local.json'
        $localBackup = Join-Path $RemotePath 'appsettings.Local.json.bak-deploy'

        Write-Host "Stopping app pool '$SiteName' ..."
        Stop-WebAppPool -Name $SiteName -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 3

        # The server copy of appsettings.Local.json holds the live BC + Daraja credentials,
        # so it must survive the extraction (it is never committed to source control).
        if (Test-Path $localSettings) {
            Copy-Item $localSettings $localBackup -Force
            Write-Host 'Keeping the existing appsettings.Local.json (live credentials).'
        }

        Write-Host "Extracting to $RemotePath ..."
        # wwwroot holds the ACME challenge folder used by win-acme; keep it.
        Expand-Archive -Path 'C:\Services\kanisa-api.zip' -DestinationPath $RemotePath -Force

        if (Test-Path $localBackup) {
            Move-Item $localBackup $localSettings -Force
        }

        $appData = Join-Path $RemotePath 'App_Data'
        New-Item -ItemType Directory -Path $appData -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $RemotePath 'wwwroot\.well-known\acme-challenge') -Force | Out-Null

        # The file-backed STK transaction store writes here, so the app pool needs modify access.
        & icacls $appData /grant "IIS AppPool\${SiteName}:(OI)(CI)M" /T | Out-Null

        Write-Host "Starting app pool '$SiteName' ..."
        Start-WebAppPool -Name $SiteName
        Start-Sleep -Seconds 3

        [pscustomobject]@{
            PoolState = (Get-WebAppPoolState -Name $SiteName).Value
            DllTime = (Get-Item (Join-Path $RemotePath 'KanisaApi.dll')).LastWriteTime
        }
    }

    Write-Host ("App pool: {0}" -f $result.PoolState)
    Write-Host ("KanisaApi.dll: {0}" -f $result.DllTime)
}
finally {
    Remove-PSSession $session
}

try {
    $health = Invoke-RestMethod 'https://kanisa.trimline.co.ke/api/health' -Headers @{ 'X-Client-Identifier' = 'kirigiti' } -TimeoutSec 40
    Write-Host ("Health: " + ($health | ConvertTo-Json -Compress))
}
catch {
    Write-Warning "Health check failed: $($_.Exception.Message)"
}

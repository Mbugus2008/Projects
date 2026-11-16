<#
.SYNOPSIS
    Generates the Business Central SOAP clients consumed by SoapBusinessCentralGateway.

.DESCRIPTION
    Runs dotnet-svcutil against each company web-service page the legacy S_Mobile API used
    (Members, MemberGroups, Payments, PaymentDetails, VoteHeads, Dimensions, Events, Sermons)
    and writes one source file per page into the output directory.

    Typical usage:
        .\scripts\generate-bc-clients.ps1 -BaseUrl "http://195.26.249.217:20248/Kanisaservice/WS/Kirigiti PCEA"

    NAV/BC usually requires Windows credentials to download the WSDL; pass -Username/-Password
    when the endpoint is not open. Some dotnet-svcutil versions spell these flags differently —
    the script prints the exact command it runs, so adjust the flags if your version complains.

.PARAMETER BaseUrl
    Company web-services root without a trailing slash, e.g.
    http://host:20248/Instance/WS/Company Name

.PARAMETER OutputDirectory
    Where the generated .cs files go. Defaults to ../Generated (git-ignored).

.PARAMETER Namespace
    Root namespace for the generated types.

.PARAMETER Pages
    Page names to generate. Defaults to the pages the Kanisa app needs.

.EXAMPLE
    .\generate-bc-clients.ps1 -BaseUrl "https://bc.example.co.ke:20248/Kanisaservice/WS/Kirigiti PCEA"

.NOTES
    After generating, implement Services/SoapBusinessCentralGateway.cs and set
    Kanisa:Provider to "Soap" in appsettings.json.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $BaseUrl,

    [string] $OutputDirectory,

    [string] $Namespace = 'KanisaApi.Bc.Generated',

    [string] $Username,
    [string] $Password,
    [string] $Domain,

    [string[]] $Pages = @('Members', 'MemberGroups', 'Payments', 'PaymentDetails', 'VoteHeads', 'Dimensions', 'Events', 'Sermons')
)

$ErrorActionPreference = 'Stop'

$BaseUrl = $BaseUrl.TrimEnd('/')
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'Generated'
}

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
Write-Host "Output directory: $OutputDirectory"

# ---------------------------------------------------------------------------------------------
# Tool check
# ---------------------------------------------------------------------------------------------
$tool = Get-Command dotnet-svcutil -ErrorAction SilentlyContinue
if (-not $tool) {
    Write-Host 'Installing dotnet-svcutil (global tool)...'
    dotnet tool install --global dotnet-svcutil
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not install dotnet-svcutil. Install it manually: dotnet tool install --global dotnet-svcutil'
    }

    $toolsPath = Join-Path $env:USERPROFILE '.dotnet\tools'
    $env:PATH = "$toolsPath;$env:PATH"
    $tool = Get-Command dotnet-svcutil -ErrorAction SilentlyContinue
    if (-not $tool) { throw 'dotnet-svcutil is installed but not on PATH. Add %USERPROFILE%\.dotnet\tools to PATH.' }
}

Write-Host "Using dotnet-svcutil from $($tool.Source)"

# ---------------------------------------------------------------------------------------------
# Generate one proxy per page
# ---------------------------------------------------------------------------------------------
$failed = [System.Collections.Generic.List[string]]::new()

foreach ($page in $Pages) {
    $wsdlUrl = "$BaseUrl/WS/$page" + '?wsdl'
    Write-Host ''
    Write-Host "=== $page ==="
    Write-Host "WSDL: $wsdlUrl"

    $svcutilArgs = @(
        $wsdlUrl
        '--outputDir', $OutputDirectory
        '--namespace', "*,${Namespace}.$page"
        '--noLogo'
        '--sync'
    )

    if ($Username) { $svcutilArgs += @('--username', $Username) }
    if ($Password) { $svcutilArgs += @('--password', $Password) }
    if ($Domain)   { $svcutilArgs += @('--domain', $Domain) }

    Write-Host ("dotnet-svcutil " + ($svcutilArgs -join ' '))
    & dotnet-svcutil @svcutilArgs

    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Failed to generate $page (exit $LASTEXITCODE)."
        $failed.Add($page)
    }
}

Write-Host ''
if ($failed.Count -gt 0) {
    Write-Warning "Generation incomplete. Failed pages: $($failed -join ', ')"
    Write-Warning 'Check the URL/credentials; NAV exposes pages at <base>/WS/<Page>?wsdl.'
}
else {
    Write-Host "All $($Pages.Count) proxies generated into $OutputDirectory." -ForegroundColor Green
    Write-Host 'Next: implement Services/SoapBusinessCentralGateway.cs, then set Kanisa:Provider = Soap.'
}

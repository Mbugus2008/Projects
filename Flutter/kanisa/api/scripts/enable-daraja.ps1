<#
.SYNOPSIS
    Switches the deployed Kanisa API to live M-Pesa (Daraja) for one client.

.DESCRIPTION
    The legacy S_Mobile API never kept Daraja credentials in config — its KanisaController read
    them per client from Mobile.dbo.[Customer Mobile Setup] (customer_key, customer_secret,
    ShortCode, passkey). This script copies those values straight into the deployed
    appsettings.Local.json on main.trimline.co.ke and sets Mpesa:Mode = Daraja.

    Secrets are passed as variables only — they are never written to the console.

.PARAMETER Client
    Tenant/client name in [Customer Mobile Setup] and in Kanisa:Tenants. Default: kirigiti

.PARAMETER SaveCredential
    Stores the prompt answers as DPAPI-encrypted PSCredential files (same mechanism as deploy.ps1),
    so later runs do not prompt.

.EXAMPLE
    .\enable-daraja.ps1 -SaveCredential

.NOTES
    Requires: WinRM access to the API server, WinRM + Invoke-Sqlcmd on the SQL server.
#>
[CmdletBinding()]
param(
    [string] $Client = 'kirigiti',
    [string] $ComputerName = 'main.trimline.co.ke',
    [string] $RemotePath = 'C:\Services\Kanisa',
    [string] $SiteName = 'Kanisa',
    [string] $PublicUrl = 'https://kanisa.trimline.co.ke',
    [string] $SqlComputer = 'trimline.co.ke',
    [string] $SqlDatabase = 'Mobile',
    [string] $SqlTable = 'Customer Mobile Setup',
    [string] $SafaricomBaseUrl = 'https://api.safaricom.co.ke',
    [string] $CredentialPath = (Join-Path $env:USERPROFILE '.kanisa-deploy.cred'),
    [string] $SqlCredentialPath = (Join-Path $env:USERPROFILE '.kanisa-sql.cred'),
    # Optional: pass a ready-made PSCredential for the SQL box instead of prompting.
    [System.Management.Automation.PSCredential] $SqlCredential,
    [switch] $SaveCredential
)

$ErrorActionPreference = 'Stop'

function Get-SavedCredential {
    param([string] $Path, [string] $UserName, [string] $Message)

    if (Test-Path $Path) {
        Write-Host "Using saved credential: $Path"
        return Import-Clixml $Path
    }

    $credential = Get-Credential -UserName $UserName -Message $Message
    if ($SaveCredential) {
        $credential | Export-Clixml $Path
        Write-Host "Credential saved (DPAPI-encrypted) to $Path"
    }
    return $credential
}

# ---------------------------------------------------------------- 1. read the Daraja settings
if ($SqlCredential) {
    if ($SaveCredential) {
        $SqlCredential | Export-Clixml $SqlCredentialPath
        Write-Host "Credential saved (DPAPI-encrypted) to $SqlCredentialPath"
    }
}
else {
    $SqlCredential = Get-SavedCredential -Path $SqlCredentialPath -UserName "$SqlComputer\Administrator" `
        -Message "Password for $SqlComputer\Administrator (S_Mobile SQL box)"
}

$sqlSession = New-PSSession -ComputerName $SqlComputer -Port 5985 -Credential $SqlCredential -Authentication Negotiate
try {
    $row = Invoke-Command -Session $sqlSession -ArgumentList $Client, $SqlDatabase, $SqlTable -ScriptBlock {
        param ($client, $database, $table)

        $query = "SELECT Customer, ShortCode, customer_key, customer_secret, passkey FROM [$table] WHERE Customer = '$client'"
        $result = Invoke-Sqlcmd -ServerInstance 'localhost' -Database $database -Query $query
        if (-not $result) { throw "No row for client '$client' in [$table]" }
        $result
    }
}
finally {
    Remove-PSSession $sqlSession
}

Write-Host "Read Daraja settings for '$($row.Customer)' (ShortCode $($row.ShortCode))."

# ---------------------------------------------------------------- 2. write to the API server
$credential = Get-SavedCredential -Path $CredentialPath -UserName "$ComputerName\Administrator" `
    -Message "Password for $ComputerName\Administrator (API server)"

$options = New-PSSessionOption -SkipCACheck -SkipCNCheck -SkipRevocationCheck -OperationTimeout 180000 -OpenTimeout 180000
$session = New-PSSession -ComputerName $ComputerName -Port 5986 -UseSSL -Credential $credential -Authentication Negotiate -SessionOption $options

try {
    $result = Invoke-Command -Session $session -ArgumentList @(
        $RemotePath, $SiteName, $Client, $PublicUrl, $SafaricomBaseUrl,
        $row.ShortCode, $row.customer_key, $row.customer_secret, $row.passkey
    ) -ScriptBlock {
        param ($remotePath, $siteName, $client, $publicUrl, $baseUrl, $shortCode, $consumerKey, $consumerSecret, $passkey)

        $path = Join-Path $remotePath 'appsettings.Local.json'
        if (-not (Test-Path $path)) { throw "Not found: $path" }

        $json = Get-Content $path -Raw | ConvertFrom-Json

        $mpesa = [pscustomobject][ordered]@{
            Mode                  = 'Daraja'
            BaseUrl               = $baseUrl
            ShortCode             = $shortCode
            Passkey               = $passkey
            ConsumerKey           = $consumerKey
            ConsumerSecret        = $consumerSecret
            CallbackUrl           = "$publicUrl/api/stkpush"
            TransactionType       = 'CustomerPayBillOnline'
            StubSettlementSeconds = 5
        }

        $json | Add-Member -NotePropertyName Mpesa -NotePropertyValue $mpesa -Force
        $json | ConvertTo-Json -Depth 10 | Set-Content -Path $path -Encoding utf8

        Import-Module WebAdministration
        Restart-WebAppPool -Name $siteName
        Start-Sleep -Seconds 6

        $check = Get-Content $path -Raw | ConvertFrom-Json
        [pscustomobject]@{
            Mode              = $check.Mpesa.Mode
            ShortCode         = $check.Mpesa.ShortCode
            CallbackUrl       = $check.Mpesa.CallbackUrl
            HasPasskey        = -not [string]::IsNullOrWhiteSpace($check.Mpesa.Passkey)
            HasConsumerKey    = -not [string]::IsNullOrWhiteSpace($check.Mpesa.ConsumerKey)
            HasConsumerSecret = -not [string]::IsNullOrWhiteSpace($check.Mpesa.ConsumerSecret)
            BcPasswordKept    = -not [string]::IsNullOrWhiteSpace($check.Kanisa.Tenants.$client.Password)
            PoolState         = (Get-WebAppPoolState -Name $siteName).Value
        }
    }
}
finally {
    Remove-PSSession $session
}

$result | Format-List

# ---------------------------------------------------------------- 3. verify
Write-Host ''
try {
    $health = Invoke-RestMethod "$PublicUrl/api/health" -Headers @{ 'X-Client-Identifier' = $Client } -TimeoutSec 40
    Write-Host ("Health: " + ($health | ConvertTo-Json -Compress))
}
catch {
    Write-Warning "Health check failed: $($_.Exception.Message)"
}

try {
    $member = Invoke-RestMethod "$PublicUrl/api/customer?phoneNo=0710563359" -Method Post -Headers @{ 'X-Client-Identifier' = $Client } -TimeoutSec 60
    Write-Host ("BC lookup still works: {0} {1}" -f $member.Contents.No, $member.Contents.Name)
}
catch {
    Write-Warning "BC lookup failed (check Kanisa:Tenants credentials): $($_.Exception.Message)"
}

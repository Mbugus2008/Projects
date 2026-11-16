param([string]$TargetName = 'TrimLine - Mwalimu National SLA - with Backup Options.docx', [switch]$Close)

$ErrorActionPreference = 'Stop'
$app = [Runtime.InteropServices.Marshal]::GetActiveObject('Word.Application')
Write-Output ("DOCS=" + $app.Documents.Count)
$found = $null
foreach ($d in $app.Documents) {
    Write-Output ($d.Name + ' | Saved=' + $d.Saved)
    if ($d.Name -eq $TargetName) { $found = $d }
}

if (-not $Close) { return }

if ($found) {
    if (-not $found.Saved) {
        Write-Output 'REFUSING: document has unsaved changes.'
        return
    }
    $found.Close(0)
    Write-Output 'CLOSED: document closed without saving.'
}
else {
    Write-Output 'NOT_OPEN'
}

if ($app.Documents.Count -eq 0) {
    $app.Quit(0)
    Write-Output 'WORD_QUIT'
}

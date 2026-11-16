param(
    [string]$Jobs   # semicolon-separated  path=accept|comments
)

$ErrorActionPreference = 'Stop'
$app = New-Object -ComObject Word.Application
$app.Visible = $false
$app.DisplayAlerts = 0

foreach ($job in ($Jobs -split ';')) {
    if ([string]::IsNullOrWhiteSpace($job)) { continue }
    $path, $mode = $job.Split('=')

    Write-Output ("--- " + $path + "  (" + $mode + ")")
    $doc = $app.Documents.Open($path, $false, $false)

    $before = "comments=$($doc.Comments.Count) revisions=$($doc.Revisions.Count)"

    if ($mode -eq 'accept') {
        if ($doc.Revisions.Count -gt 0) { $doc.Revisions.AcceptAll() }
    }

    if ($doc.Comments.Count -gt 0) {
        try { $doc.DeleteAllComments() }
        catch {
            while ($doc.Comments.Count -gt 0) { $doc.Comments.Item(1).Delete() }
        }
    }

    $after = "comments=$($doc.Comments.Count) revisions=$($doc.Revisions.Count)"
    Write-Output ("    before: " + $before)
    Write-Output ("    after : " + $after)

    $doc.Save()
    $doc.Close(0)
}

$app.Quit()
Write-Output 'DONE'

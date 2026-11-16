param([string]$Paths)

Add-Type -AssemblyName System.IO.Compression.FileSystem

foreach ($p in ($Paths -split '\|')) {
    if (-not (Test-Path -LiteralPath $p)) { Write-Output "MISSING: $p"; continue }
    try {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($p)
    }
    catch {
        Write-Output ("LOCKED/ERROR: " + $p); continue
    }
    $names = @($zip.Entries | ForEach-Object { $_.FullName })
    $e = $zip.Entries | Where-Object { $_.FullName -eq 'word/document.xml' }
    $sr = New-Object System.IO.StreamReader($e.Open())
    $c = $sr.ReadToEnd()
    $sr.Close()
    $zip.Dispose()

    $hasCommentsPart = ($names -contains 'word/comments.xml')
    $ins = ([regex]::Matches($c, '<w:ins ')).Count
    $del = ([regex]::Matches($c, '<w:del ')).Count
    $cr = ([regex]::Matches($c, '<w:commentReference')).Count
    Write-Output ("{0}`n    commentsPart={1}  commentRefs={2}  insertions={3}  deletions={4}" -f $p, $hasCommentsPart, $cr, $ins, $del)
}

param(
    [string]$Path = 'd:\Projects\Docs\Mwalimu\TrimLine - SLA - Template.docx',
    [string]$RelId = 'rId8',
    [string]$MediaTarget = 'word/media/image2.png',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$RNS = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
$ANS = 'http://schemas.openxmlformats.org/drawingml/2006/main'
$VNS = 'urn:schemas-microsoft-com:vml'

Add-Type -AssemblyName System.IO.Compression.FileSystem

$parts = @('word/document.xml', 'word/header1.xml', 'word/header2.xml', 'word/footer1.xml', 'word/footer2.xml', 'word/footer3.xml')

$zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
$contents = @{}
foreach ($name in $parts) {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
    if (-not $entry) { continue }
    $sr = New-Object System.IO.StreamReader($entry.Open())
    $contents[$name] = $sr.ReadToEnd()
    $sr.Close()
}
$relsEntry = $zip.Entries | Where-Object { $_.FullName -eq 'word/_rels/document.xml.rels' }
$sr = New-Object System.IO.StreamReader($relsEntry.Open())
$rels = $sr.ReadToEnd()
$sr.Close()
$zip.Dispose()

$removed = 0
foreach ($name in @($contents.Keys)) {
    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.LoadXml($contents[$name])
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('w', $WNS)
    $ns.AddNamespace('r', $RNS)
    $ns.AddNamespace('a', $ANS)
    $ns.AddNamespace('v', $VNS)

    $hits = @()
    $hits += @($doc.SelectNodes("//a:blip[@r:embed='$RelId']", $ns))
    $hits += @($doc.SelectNodes("//v:imagedata[@r:id='$RelId']", $ns))

    foreach ($h in $hits) {
        $run = $h
        while ($run -and $run.LocalName -ne 'r') { $run = $run.ParentNode }
        if (-not $run) { Write-Output "  no run ancestor in $name"; continue }
        $para = $run
        while ($para -and $para.LocalName -ne 'p') { $para = $para.ParentNode }
        $ptext = if ($para) { (($para.SelectNodes('.//w:t', $ns) | ForEach-Object { $_.InnerText }) -join '') } else { '' }
        Write-Output "  [$name] removing picture run; paragraph text: <$ptext>"
        if (-not $DryRun) { $run.ParentNode.RemoveChild($run) | Out-Null }
        $removed++
    }

    if (-not $DryRun) { $contents[$name] = $doc.OuterXml }
}

if ($DryRun) {
    Write-Output "DRY RUN: would remove $removed run(s)"
    return
}

# drop the relationship and the media part
$relsAfter = $rels -replace ('<Relationship Id="' + $RelId + '"[^>]*/>'), ''
if ($relsAfter -eq $rels) { Write-Output "WARNING: relationship $RelId not found in rels" }

$zip = [System.IO.Compression.ZipFile]::Open($Path, [System.IO.Compression.ZipArchiveMode]::Update)
foreach ($name in @($contents.Keys)) {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
    if ($entry) { $entry.Delete() }
    $new = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
    $sw = New-Object System.IO.StreamWriter($new.Open(), (New-Object System.Text.UTF8Encoding($false)))
    $sw.Write($contents[$name])
    $sw.Flush(); $sw.Close()
}
$entry = $zip.Entries | Where-Object { $_.FullName -eq 'word/_rels/document.xml.rels' }
$entry.Delete()
$new = $zip.CreateEntry('word/_rels/document.xml.rels', [System.IO.Compression.CompressionLevel]::Optimal)
$sw = New-Object System.IO.StreamWriter($new.Open(), (New-Object System.Text.UTF8Encoding($false)))
$sw.Write($relsAfter)
$sw.Flush(); $sw.Close()

$media = $zip.Entries | Where-Object { $_.FullName -eq $MediaTarget }
if ($media) { $media.Delete(); Write-Output "deleted: $MediaTarget" }
$zip.Dispose()

Write-Output "REMOVED $removed picture run(s)"

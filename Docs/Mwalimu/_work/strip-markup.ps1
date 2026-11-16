param(
    [string]$Jobs   # semicolon separated : path=accept|comments
)

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$commentParts = @('word/comments.xml', 'word/commentsExtended.xml', 'word/commentsIds.xml', 'word/people.xml')

function Remove-CommentAnchors($doc, $ns) {
    $n = 0
    foreach ($x in @($doc.SelectNodes('//w:commentRangeStart', $ns))) { $x.ParentNode.RemoveChild($x) | Out-Null; $n++ }
    foreach ($x in @($doc.SelectNodes('//w:commentRangeEnd', $ns))) { $x.ParentNode.RemoveChild($x) | Out-Null; $n++ }
    foreach ($x in @($doc.SelectNodes('//w:commentReference', $ns))) {
        $r = $x
        while ($r -and $r.LocalName -ne 'r') { $r = $r.ParentNode }
        if ($r -and $r.ParentNode) { $r.ParentNode.RemoveChild($r) | Out-Null }
        elseif ($x.ParentNode) { $x.ParentNode.RemoveChild($x) | Out-Null }
        $n++
    }
    return $n
}

function Accept-Revisions($doc, $ns) {
    $removed = 0; $unwrapped = 0
    foreach ($x in @($doc.SelectNodes('//w:del', $ns))) { $x.ParentNode.RemoveChild($x) | Out-Null; $removed++ }
    foreach ($x in @($doc.SelectNodes('//w:delText', $ns))) { if ($x.ParentNode) { $x.ParentNode.RemoveChild($x) | Out-Null; $removed++ } }
    foreach ($x in @($doc.SelectNodes('//w:pPrChange', $ns))) { $x.ParentNode.RemoveChild($x) | Out-Null; $removed++ }
    foreach ($x in @($doc.SelectNodes('//w:rPrChange', $ns))) { $x.ParentNode.RemoveChild($x) | Out-Null; $removed++ }
    foreach ($x in @($doc.SelectNodes('//w:ins', $ns))) {
        $parent = $x.ParentNode
        if (-not $parent) { continue }
        foreach ($child in @($x.ChildNodes)) { $parent.InsertBefore($child, $x) | Out-Null }
        $parent.RemoveChild($x) | Out-Null
        $unwrapped++
    }
    return "removed=$removed unwrapped=$unwrapped"
}

foreach ($job in ($Jobs -split ';')) {
    if ([string]::IsNullOrWhiteSpace($job)) { continue }
    $path, $mode = $job.Split('=')
    Write-Output ("--- " + $path + "   (" + $mode + ")")

    $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
    $partNames = @($zip.Entries | Where-Object { $_.FullName -eq 'word/document.xml' -or $_.FullName -eq 'word/_rels/document.xml.rels' -or $_.FullName -eq '[Content_Types].xml' } | ForEach-Object { $_.FullName })
    $contents = @{}
    foreach ($name in $partNames) {
        $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
        $sr = New-Object System.IO.StreamReader($entry.Open())
        $contents[$name] = $sr.ReadToEnd()
        $sr.Close()
    }
    $zip.Dispose()

    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.LoadXml($contents['word/document.xml'])
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('w', $WNS)

    if ($mode -eq 'accept') { Write-Output ("    revisions: " + (Accept-Revisions $doc $ns)) }
    Write-Output ("    comment anchors removed: " + (Remove-CommentAnchors $doc $ns))

    $contents['word/document.xml'] = $doc.OuterXml

    $rels = $contents['word/_rels/document.xml.rels']
    foreach ($rel in @([regex]::Matches($rels, '<Relationship[^>]*/>'))) {
        if ($rel.Value -match 'comments\.xml|commentsExtended\.xml|commentsIds\.xml|people\.xml') { $rels = $rels.Replace($rel.Value, '') }
    }
    $contents['word/_rels/document.xml.rels'] = $rels

    $ct = $contents['[Content_Types].xml']
    foreach ($ov in @([regex]::Matches($ct, '<Override[^>]*/>'))) {
        if ($ov.Value -match 'comments\.xml|commentsExtended\.xml|commentsIds\.xml|people\.xml') { $ct = $ct.Replace($ov.Value, '') }
    }
    $contents['[Content_Types].xml'] = $ct

    $zip = [System.IO.Compression.ZipFile]::Open($path, [System.IO.Compression.ZipArchiveMode]::Update)
    foreach ($name in @($contents.Keys)) {
        $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
        if (-not $entry) { continue }
        $entry.Delete()
        $new = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
        $sw = New-Object System.IO.StreamWriter($new.Open(), (New-Object System.Text.UTF8Encoding($false)))
        $sw.Write($contents[$name])
        $sw.Flush(); $sw.Close()
    }
    foreach ($name in $commentParts) {
        $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
        if ($entry) { $entry.Delete(); Write-Output "    deleted part $name" }
    }
    $zip.Dispose()
    Write-Output '    saved'
}
Write-Output 'DONE'

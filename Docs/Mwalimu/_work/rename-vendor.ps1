param(
    [string]$Path = 'd:\Projects\Docs\Mwalimu\TrimLine - SLA - Template.docx'
)

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$XMLNS = 'http://www.w3.org/XML/1998/namespace'

$pairs = @(
    @('TRIMLINE SYSTEMS & SOLUTIONS', 'MELLIS INSURANCE'),
    @('TrimLine Systems & Solutions Ltd', 'Mellis Insurance Ltd'),
    @('Trimline Systems & Solutions Ltd', 'Mellis Insurance Ltd'),
    @('TrimLine Systems & Solutions', 'Mellis Insurance'),
    @('Trimline Systems & Solutions', 'Mellis Insurance'),
    @('TRIMLINE', 'MELLIS INSURANCE'),
    @('TrimLine', 'Mellis Insurance'),
    @('Trimline', 'Mellis Insurance')
)

function Set-NodeText($node, [string]$text) {
    $node.InnerText = $text
    if ($text -match '^\s|\s$') {
        $existing = $node.Attributes['space', $XMLNS]
        if ($existing) { $existing.Value = 'preserve' }
        else {
            $attr = $node.OwnerDocument.CreateAttribute('space', $XMLNS)
            $attr.Value = 'preserve'
            $node.Attributes.Append($attr)
        }
    }
}

function Replace-InParagraph($p, $ns) {
    $tNodes = @($p.SelectNodes('.//w:t', $ns))
    if ($tNodes.Count -eq 0) { return 0 }
    $count = 0
    $guard = 0
    while ($guard -lt 300) {
        $guard++
        $texts = @($tNodes | ForEach-Object { $_.InnerText })
        $full = -join $texts
        $applied = $false
        foreach ($pair in $pairs) {
            $idx = $full.IndexOf($pair[0], [StringComparison]::Ordinal)
            if ($idx -lt 0) { continue }

            $cum = 0; $si = -1; $sOff = 0; $ei = -1; $eOff = 0
            $endPos = $idx + $pair[0].Length
            for ($k = 0; $k -lt $texts.Count; $k++) {
                $len = $texts[$k].Length
                if ($si -lt 0 -and $idx -lt ($cum + $len)) { $si = $k; $sOff = $idx - $cum }
                if ($endPos -le ($cum + $len)) { $ei = $k; $eOff = $endPos - $cum; break }
                $cum += $len
            }
            if ($si -lt 0 -or $ei -lt 0) { continue }

            $prefix = $texts[$si].Substring(0, $sOff)
            $suffix = $texts[$ei].Substring($eOff)

            if ($si -eq $ei) {
                Set-NodeText $tNodes[$si] ($prefix + $pair[1] + $suffix)
            }
            else {
                Set-NodeText $tNodes[$si] ($prefix + $pair[1])
                for ($m = $si + 1; $m -lt $ei; $m++) { Set-NodeText $tNodes[$m] '' }
                Set-NodeText $tNodes[$ei] $suffix
            }
            $count++
            $applied = $true
            break
        }
        if (-not $applied) { break }
    }
    return $count
}

Add-Type -AssemblyName System.IO.Compression.FileSystem

$parts = @('word/document.xml', 'word/header1.xml', 'word/header2.xml', 'word/footer1.xml', 'word/footer2.xml', 'word/footer3.xml', 'word/footnotes.xml', 'word/endnotes.xml')

$contents = @{}
$zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
foreach ($name in $parts) {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
    if (-not $entry) { continue }
    $sr = New-Object System.IO.StreamReader($entry.Open())
    $contents[$name] = $sr.ReadToEnd()
    $sr.Close()
}
$zip.Dispose()

foreach ($name in @($contents.Keys)) {
    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.LoadXml($contents[$name])
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('w', $WNS)

    $total = 0
    foreach ($p in $doc.SelectNodes('//w:p', $ns)) {
        $total += (Replace-InParagraph $p $ns)
    }
    $contents[$name] = $doc.OuterXml
    Write-Output ("$name : $total replacement(s)")
}

$zip = [System.IO.Compression.ZipFile]::Open($Path, [System.IO.Compression.ZipArchiveMode]::Update)
foreach ($name in @($contents.Keys)) {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
    if ($entry) { $entry.Delete() }
    $new = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
    $sw = New-Object System.IO.StreamWriter($new.Open(), (New-Object System.Text.UTF8Encoding($false)))
    $sw.Write($contents[$name])
    $sw.Flush(); $sw.Close()
}
$zip.Dispose()

Write-Output '--- remaining "trimline" matches ---'
$zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
foreach ($e in $zip.Entries) {
    if ($e.FullName -notlike 'word/*.xml') { continue }
    $sr = New-Object System.IO.StreamReader($e.Open())
    $c = $sr.ReadToEnd()
    $sr.Close()
    $m = [regex]::Matches($c, '(?i)trimline')
    if ($m.Count -gt 0) { Write-Output ("  " + $e.FullName + " : " + $m.Count) }
}
$zip.Dispose()

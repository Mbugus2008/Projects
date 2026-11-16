param(
    [string]$Source = 'd:\Projects\Docs\Mwalimu\TrimLine - SLA - Template.docx',
    [string]$Target = 'd:\Projects\Docs\Mwalimu\Draft SLA.docx'
)

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$XMLNS = 'http://www.w3.org/XML/1998/namespace'
$TOKEN = '§§SACCOACT§§'

$pairs = @(
    @('Sacco Societies Act', $TOKEN),
    @('SACCO-owned', '[CLIENT NAME]-owned'),
    @('the Sacco', '[CLIENT NAME]'),
    @('The Sacco', '[CLIENT NAME]'),
    @('Sacco’s', '[CLIENT NAME]’s'),
    @('Sacco''s', '[CLIENT NAME]''s'),
    @('Sacco', '[CLIENT NAME]')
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

function Replace-InParagraph($p, $ns, $table) {
    $tNodes = @($p.SelectNodes('.//w:t', $ns))
    if ($tNodes.Count -eq 0) { return 0 }
    $count = 0
    $guard = 0
    while ($guard -lt 300) {
        $guard++
        $texts = @($tNodes | ForEach-Object { $_.InnerText })
        $full = -join $texts
        $applied = $false
        foreach ($pair in $table) {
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

# ---------- load ----------
$zip = [System.IO.Compression.ZipFile]::OpenRead($Source)
$partNames = @($zip.Entries | Where-Object { $_.FullName -like 'word/*.xml' -or $_.FullName -eq '[Content_Types].xml' -or $_.FullName -like 'word/_rels/*' } | ForEach-Object { $_.FullName })
$contents = @{}
foreach ($name in $partNames) {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
    $sr = New-Object System.IO.StreamReader($entry.Open())
    $contents[$name] = $sr.ReadToEnd()
    $sr.Close()
}
$zip.Dispose()

# ---------- 1. document body work ----------
$doc = New-Object System.Xml.XmlDocument
$doc.PreserveWhitespace = $true
$doc.LoadXml($contents['word/document.xml'])
$ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
$ns.AddNamespace('w', $WNS)

function Get-ParaText($p) { return (($p.SelectNodes('.//w:t', $ns) | ForEach-Object { $_.InnerText }) -join '') }

# 1a. vendor address placeholder
$toDelete = @()
foreach ($p in @($doc.SelectNodes('//w:p', $ns))) {
    $t = Get-ParaText $p
    if ($t -match 'Bihi Towers') {
        $nodes = @($p.SelectNodes('.//w:t', $ns))
        Set-NodeText $nodes[0] '[COMPANY ADDRESS]'
        for ($m = 1; $m -lt $nodes.Count; $m++) { Set-NodeText $nodes[$m] '' }
        Write-Output 'ADDRESS: vendor address replaced with [COMPANY ADDRESS]'
    }
    elseif ($t -match '35351') {
        $toDelete += $p
    }
}
foreach ($p in $toDelete) {
    if ($p.ParentNode) { $p.ParentNode.RemoveChild($p) | Out-Null }
    Write-Output 'ADDRESS: redundant second address line removed'
}

# 1b. remove comment anchors
$removedComments = 0
foreach ($node in @($doc.SelectNodes('//w:commentRangeStart', $ns))) { $node.ParentNode.RemoveChild($node) | Out-Null; $removedComments++ }
foreach ($node in @($doc.SelectNodes('//w:commentRangeEnd', $ns))) { $node.ParentNode.RemoveChild($node) | Out-Null; $removedComments++ }
foreach ($node in @($doc.SelectNodes('//w:commentReference', $ns))) {
    $holder = $node
    while ($holder -and $holder.LocalName -ne 'r') { $holder = $holder.ParentNode }
    if ($holder -and $holder.ParentNode) { $holder.ParentNode.RemoveChild($holder) | Out-Null }
    else { $node.ParentNode.RemoveChild($node) | Out-Null }
    $removedComments++
}
Write-Output "COMMENTS: removed $removedComments comment anchor element(s) from the body"

# 1c. Sacco -> client placeholder
$saccoCount = 0
foreach ($p in $doc.SelectNodes('//w:p', $ns)) {
    $saccoCount += (Replace-InParagraph $p $ns $pairs)
    # restore the protected legal name
    foreach ($t in $p.SelectNodes('.//w:t', $ns)) {
        if ($t.InnerText.Contains($TOKEN)) { Set-NodeText $t ($t.InnerText.Replace($TOKEN, 'Sacco Societies Act')) }
    }
}
Write-Output "SACCO: $saccoCount replacement(s)"

$contents['word/document.xml'] = $doc.OuterXml

# also restore token anywhere else in the body of the file
$contents['word/document.xml'] = $contents['word/document.xml'].Replace($TOKEN, 'Sacco Societies Act')

# ---------- 3. strip comment parts, rels and content types ----------
$commentParts = @('word/comments.xml', 'word/commentsExtended.xml', 'word/commentsIds.xml', 'word/people.xml')

$rels = $contents['word/_rels/document.xml.rels']
foreach ($rel in @([regex]::Matches($rels, '<Relationship[^>]*/>'))) {
    $v = $rel.Value
    if ($v -match 'comments\.xml|commentsExtended\.xml|commentsIds\.xml|people\.xml') {
        $rels = $rels.Replace($v, '')
        Write-Output ('RELS: dropped ' + $v.Substring(0, [Math]::Min(80, $v.Length)))
    }
}
$contents['word/_rels/document.xml.rels'] = $rels

$ct = $contents['[Content_Types].xml']
foreach ($ov in @([regex]::Matches($ct, '<Override[^>]*/>'))) {
    $v = $ov.Value
    if ($v -match 'comments\.xml|commentsExtended\.xml|commentsIds\.xml|people\.xml') {
        $ct = $ct.Replace($v, '')
    }
}
$contents['[Content_Types].xml'] = $ct

# ---------- write ----------
if (Test-Path -LiteralPath $Target) { Remove-Item -LiteralPath $Target -Force }
Copy-Item -LiteralPath $Source -Destination $Target -Force

$zip = [System.IO.Compression.ZipFile]::Open($Target, [System.IO.Compression.ZipArchiveMode]::Update)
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
    if ($entry) { $entry.Delete(); Write-Output "PART: deleted $name" }
}
$zip.Dispose()

Write-Output "WROTE: $Target"

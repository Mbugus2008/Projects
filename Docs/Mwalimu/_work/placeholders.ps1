param(
    [string]$Source = 'd:\Projects\Docs\Mwalimu\TrimLine - Mwalimu National SLA - revised.docx',
    [string]$Target = 'd:\Projects\Docs\Mwalimu\TrimLine - SLA - Template.docx'
)

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$XMLNS = 'http://www.w3.org/XML/1998/namespace'

# Longest / most specific first.
$pairs = @(
    @('MWALIMU NATIONAL SAVINGS AND CREDIT COOPERATIVE SOCIETY LIMITED', '[CLIENT NAME]'),
    @('Mwalimu National Savings and Credit Cooperative Society Limited', '[CLIENT NAME]'),
    @('Mwalimu National Savings And Credit Cooperative', '[CLIENT NAME]'),
    @('Mwalimu Towers, Hill Lane- Off Mara Road and of P. O. Box 62641- 00200, Nairobi', '[CLIENT ADDRESS]'),
    @('Mwalimu National', '[CLIENT NAME]'),
    @('150,000.00', '[SUPPORT FEE]'),
    @('21,000.00', '[VAT]'),
    @('171,000.00', '[TOTAL]')
)

function Set-NodeText($node, [string]$text) {
    $node.InnerText = $text
    if ($text -match '^\s|\s$') {
        $existing = $node.Attributes['space', $XMLNS]
        if ($existing) {
            $existing.Value = 'preserve'
        }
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
$zip = [System.IO.Compression.ZipFile]::OpenRead($Source)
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
    $paras = @($doc.SelectNodes('//w:p', $ns))
    foreach ($p in $paras) {
        $total += (Replace-InParagraph $p $ns)
    }

    # Tidy the signature block: the client name is split over two lines there.
    for ($q = 0; $q -lt $paras.Count; $q++) {
        $t = (($paras[$q].SelectNodes('.//w:t', $ns) | ForEach-Object { $_.InnerText }) -join '').Trim()
        if ($t -eq '[CLIENT NAME])' -and ($q + 1) -lt $paras.Count) {
            $next = (($paras[$q + 1].SelectNodes('.//w:t', $ns) | ForEach-Object { $_.InnerText }) -join '').Trim()
            if ($next -eq 'Society Limited by)') {
                $nodesA = @($paras[$q].SelectNodes('.//w:t', $ns))
                Set-NodeText $nodesA[0] '[CLIENT NAME] Society Limited)'
                for ($m = 1; $m -lt $nodesA.Count; $m++) { Set-NodeText $nodesA[$m] '' }
                $nodesB = @($paras[$q + 1].SelectNodes('.//w:t', $ns))
                Set-NodeText $nodesB[0] 'by)'
                for ($m = 1; $m -lt $nodesB.Count; $m++) { Set-NodeText $nodesB[$m] '' }
                Write-Output "$name : signature block tidied"
                break
            }
        }
    }

    Write-Output ("$name : $total replacement(s)")
    $contents[$name] = $doc.OuterXml
}

if (Test-Path -LiteralPath $Target) { Remove-Item -LiteralPath $Target -Force }
Copy-Item -LiteralPath $Source -Destination $Target -Force

$zip = [System.IO.Compression.ZipFile]::Open($Target, [System.IO.Compression.ZipArchiveMode]::Update)
foreach ($name in @($contents.Keys)) {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
    if ($entry) { $entry.Delete() }
    $new = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
    $sw = New-Object System.IO.StreamWriter($new.Open(), (New-Object System.Text.UTF8Encoding($false)))
    $sw.Write($contents[$name])
    $sw.Flush(); $sw.Close()
}
$zip.Dispose()

Write-Output "WROTE: $Target"

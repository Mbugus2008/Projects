param([string]$Path = 'd:\Projects\Docs\Mwalimu\TrimLine - Mwalimu National SLA - revised.docx')

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
foreach ($partName in @('word/document.xml','word/header1.xml','word/header2.xml','word/footer1.xml','word/footer2.xml','word/footer3.xml')) {
$entry = $zip.Entries | Where-Object { $_.FullName -eq $partName }
if (-not $entry) { continue }
$sr = New-Object System.IO.StreamReader($entry.Open())
$xmlText = $sr.ReadToEnd()
$sr.Close()
Write-Output "===================== $partName ====================="

$doc = New-Object System.Xml.XmlDocument
$doc.PreserveWhitespace = $true
$doc.LoadXml($xmlText)
$ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
$ns.AddNamespace('w', $WNS)
$body = $doc.SelectSingleNode('//w:body', $ns)

$needles = @('Mwalimu', 'FANAKA', 'Fanaka', '850,000', '136,000', '986,000', 'Kshs', 'KES')

$i = 0
foreach ($p in $body.SelectNodes('.//w:p', $ns)) {
    $runs = @($p.SelectNodes('.//w:t', $ns))
    $full = ($runs | ForEach-Object { $_.InnerText }) -join ''
    $hit = $false
    foreach ($n in $needles) { if ($full.Contains($n)) { $hit = $true; break } }
    if ($hit) {
        Write-Output "--- P$i  ($($runs.Count) runs) ---"
        Write-Output ("FULL: " + $full)
        $j = 0
        foreach ($r in $runs) { Write-Output ("   [$j] <" + $r.InnerText + ">"); $j++ }
    }
    $i++
}
}
$zip.Dispose()

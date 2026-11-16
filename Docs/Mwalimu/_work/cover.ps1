param([string]$Path = 'd:\Projects\Docs\Mwalimu\TrimLine - Mwalimu National SLA - revised.docx', [int]$Limit = 20)

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
$entry = $zip.Entries | Where-Object { $_.FullName -eq 'word/document.xml' }
$sr = New-Object System.IO.StreamReader($entry.Open())
$xmlText = $sr.ReadToEnd()
$sr.Close()
$zip.Dispose()

$doc = New-Object System.Xml.XmlDocument
$doc.PreserveWhitespace = $true
$doc.LoadXml($xmlText)
$ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
$ns.AddNamespace('w', $WNS)

$i = 0
foreach ($p in $doc.SelectNodes('//w:p', $ns)) {
    $text = (($p.SelectNodes('.//w:t', $ns) | ForEach-Object { $_.InnerText }) -join '')
    if ($text.Trim().Length -gt 0) {
        Write-Output ("[$i] " + $text)
        $i++
        if ($i -ge $Limit) { break }
    }
    $i = $i
}

param([string]$Path = 'd:\Projects\Docs\Mwalimu\Draft SLA.docx')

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

$fixed = 0
foreach ($p in $doc.SelectNodes('//w:p', $ns)) {
    $nodes = @($p.SelectNodes('.//w:t', $ns))
    $t = (($nodes | ForEach-Object { $_.InnerText }) -join '').Trim()
    if ($t -eq '[CLIENT NAME] Society Limited)') {
        $nodes[0].InnerText = '[CLIENT NAME])'
        for ($m = 1; $m -lt $nodes.Count; $m++) { $nodes[$m].InnerText = '' }
        $fixed++
        Write-Output 'FIXED: signature line now reads [CLIENT NAME])'
    }
}
if ($fixed -eq 0) { Write-Output 'Nothing to fix.'; return }

$zip = [System.IO.Compression.ZipFile]::Open($Path, [System.IO.Compression.ZipArchiveMode]::Update)
$entry = $zip.Entries | Where-Object { $_.FullName -eq 'word/document.xml' }
$entry.Delete()
$new = $zip.CreateEntry('word/document.xml', [System.IO.Compression.CompressionLevel]::Optimal)
$sw = New-Object System.IO.StreamWriter($new.Open(), (New-Object System.Text.UTF8Encoding($false)))
$sw.Write($doc.OuterXml)
$sw.Flush(); $sw.Close()
$zip.Dispose()
Write-Output 'SAVED'

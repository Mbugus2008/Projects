param([string]$Path = 'd:\Projects\Docs\Mwalimu\TrimLine - SLA - Template.docx')

Add-Type -AssemblyName System.IO.Compression.FileSystem
$out = 'd:\Projects\Docs\Mwalimu\_work\media'
New-Item -ItemType Directory -Force -Path $out | Out-Null

$zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
foreach ($e in $zip.Entries) {
    if ($e.FullName -like 'word/media/*') {
        $dest = Join-Path $out ([System.IO.Path]::GetFileName($e.FullName))
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($e, $dest, $true)
        Write-Output ($e.FullName + ' -> ' + $dest + '  ' + $e.Length + ' bytes')
    }
}
$r = $zip.Entries | Where-Object { $_.FullName -eq 'word/_rels/document.xml.rels' }
$sr = New-Object System.IO.StreamReader($r.Open())
$c = $sr.ReadToEnd()
$sr.Close()
$zip.Dispose()
Write-Output '--- relationships ---'
Write-Output $c

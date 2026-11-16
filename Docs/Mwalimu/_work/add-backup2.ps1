param(
    [string]$Source = 'd:\Projects\Docs\Mwalimu\_work\source.docx',
    [string]$Target = 'd:\Projects\Docs\Mwalimu\TrimLine - Mwalimu National SLA - revised.docx'
)

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'

function Esc([string]$s) {
    return $s.Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;')
}

$RPR = '<w:rPr><w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman"/><w:sz w:val="22"/><w:szCs w:val="22"/></w:rPr>'
$RPRB = '<w:rPr><w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman"/><w:b/><w:sz w:val="22"/><w:szCs w:val="22"/></w:rPr>'

function BodyPara([string]$text) {
    return '<w:p><w:pPr><w:pStyle w:val="EndnoteText"/><w:ind w:left="792"/><w:jc w:val="both"/>' + $RPR + '</w:pPr>' +
           '<w:r>' + $RPR + '<w:t xml:space="preserve">' + (Esc $text) + '</w:t></w:r></w:p>'
}

function FlatPara([string]$text) {
    return '<w:p><w:pPr>' + $RPR + '</w:pPr><w:r>' + $RPR + '<w:t xml:space="preserve">' + (Esc $text) + '</w:t></w:r></w:p>'
}

function HeadingPara([string]$text) {
    return '<w:p><w:pPr><w:pStyle w:val="Heading2"/>' + $RPRB + '</w:pPr>' +
           '<w:r>' + $RPRB + '<w:t xml:space="preserve">' + (Esc $text) + '</w:t></w:r></w:p>'
}

$section = @(
    (HeadingPara ' Backup Services'),
    (BodyPara 'The backup services described below form part of the support services set out in clause 4.1 and are included in the annual support fee. They are a standing obligation of TrimLine Systems & Solutions, shall be performed without further instruction from Mwalimu National, and shall not be treated as an out of scope item or charged separately.'),
    (BodyPara '4.7.1 TrimLine Systems & Solutions shall take a full backup of the in-scope systems automatically every day and shall transmit that backup automatically by email to the email address or addresses nominated in writing by Mwalimu National, without any manual intervention by either party.'),
    (BodyPara '4.7.2 The backup shall be delivered to Mwalimu National no later than 06:00 hours on the day following the backup date. If a backup fails or cannot be delivered, TrimLine Systems & Solutions shall notify Mwalimu National in writing before 09:00 hours that day and shall re-transmit the backup within four (4) business hours.'),
    (BodyPara '4.7.3 Each backup shall be delivered as a password-protected, encrypted archive (AES-256). The password shall be communicated to Mwalimu National separately, through a channel other than email.'),
    (BodyPara '4.7.4 Each backup shall contain, as a minimum, the application databases, application configurations, application binaries, the ATM Bridge and Go Mobile integration settings, and the integration logs covering the period since the previous backup.'),
    (BodyPara '4.7.5 Where an email delivery fails or is rejected, including where a backup exceeds the email attachment size limit, TrimLine Systems & Solutions shall deliver the backup by an alternative secure method agreed with Mwalimu National, at no additional cost.'),
    (BodyPara '4.7.6 TrimLine Systems & Solutions shall maintain a backup delivery register recording the date and time of each backup, its size, the time of delivery and any failure, and shall share the register with Mwalimu National monthly and upon request.'),
    (BodyPara '4.7.7 Mwalimu National shall nominate the recipient email address or addresses in writing and shall keep the nomination current. A change of nominated address or addresses shall take effect on seven (7) days written notice.'),
    (BodyPara '4.7.8 Three (3) consecutive failures to deliver a daily backup shall be treated as a High priority incident under clause 4.6 and shall count as a failure of the service levels for the purposes of clause 7.1.2.'),
    (BodyPara '4.7.9 TrimLine Systems & Solutions shall provide reasonable assistance, at no additional charge, in restoring data from a delivered backup upon request by Mwalimu National.'),
    (BodyPara '4.7.10 Personal data contained in backups shall be handled in accordance with the Data Protection Act, 2019 and with the confidentiality provisions of this Agreement.'),
    (BodyPara '4.7.11 Backups shall cover only the systems listed in this clause. Data held in third-party, core banking or SACCO-owned systems that fall outside the agreed scope shall be backed up by Mwalimu National or by its other service providers.')
)

$scopeItem = FlatPara '4.1.6 Automated daily backup transmitted to Mwalimu National by email (see clause 4.7)'
$obligationItem = FlatPara '4.3.1.3 Transmit an automated daily backup of the in-scope systems to the email address(es) nominated by Mwalimu National, in accordance with clause 4.7.'

# --- load document ---
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($Source)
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
$body = $doc.SelectSingleNode('//w:body', $ns)

function Get-ParaText($p) {
    return (($p.SelectNodes('.//w:t', $ns) | ForEach-Object { $_.InnerText }) -join '')
}

function New-Fragment([string[]]$frags) {
    $wrapper = '<root xmlns:w="' + $WNS + '">' + ($frags -join '') + '</root>'
    $tmp = New-Object System.Xml.XmlDocument
    $tmp.PreserveWhitespace = $true
    $tmp.LoadXml($wrapper)
    return $tmp.DocumentElement
}

function InsertAfterPara([string]$match, [string]$xml, [string]$label) {
    $anchor = $null
    foreach ($p in $body.SelectNodes('w:p', $ns)) {
        if ((Get-ParaText $p) -match $match) { $anchor = $p; break }
    }
    if (-not $anchor) { throw "Could not find paragraph: $label" }
    $frag = New-Fragment @($xml)
    foreach ($n in @($frag.ChildNodes)) {
        $anchor.ParentNode.InsertAfter($doc.ImportNode($n, $true), $anchor)
    }
    Write-Output "INSERTED AFTER: $label"
}

# 1) Service Scope list item 4.1.6
InsertAfterPara 'Monthly system health check' $scopeItem '4.1.5 Monthly system health check'

# 2) TrimLine obligations item 4.3.1.3
InsertAfterPara 'Appropriate notification to' $obligationItem '4.3.1.2 Appropriate notification'

# 3) New section 4.7 before "5. Payments"
$payAnchor = $null
foreach ($p in $body.SelectNodes('w:p', $ns)) {
    if ((Get-ParaText $p) -match '^\s*5\.\s*Payments') { $payAnchor = $p; break }
}
if (-not $payAnchor) { throw 'Could not find the "5. Payments" heading.' }
$frag2 = New-Fragment $section
foreach ($n in @($frag2.ChildNodes)) {
    $payAnchor.ParentNode.InsertBefore($doc.ImportNode($n, $true), $payAnchor)
}
Write-Output 'INSERTED BEFORE: 5. Payments'

# --- write back ---
if (Test-Path -LiteralPath $Target) { Remove-Item -LiteralPath $Target -Force }
Copy-Item -LiteralPath $Source -Destination $Target -Force
$zip = [System.IO.Compression.ZipFile]::Open($Target, [System.IO.Compression.ZipArchiveMode]::Update)
$entry = $zip.Entries | Where-Object { $_.FullName -eq 'word/document.xml' }
$entry.Delete()
$new = $zip.CreateEntry('word/document.xml', [System.IO.Compression.CompressionLevel]::Optimal)
$sw = New-Object System.IO.StreamWriter($new.Open(), (New-Object System.Text.UTF8Encoding($false)))
$sw.Write($doc.OuterXml)
$sw.Flush(); $sw.Close()
$zip.Dispose()

Write-Output "WROTE: $Target"
Write-Output ("SIZE: " + (Get-Item -LiteralPath $Target).Length)

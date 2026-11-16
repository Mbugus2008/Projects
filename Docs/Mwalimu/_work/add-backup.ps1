param(
    [string]$Source = 'd:\Projects\Docs\Mwalimu\_work\source.docx',
    [string]$Target = 'd:\Projects\Docs\Mwalimu\TrimLine - Mwalimu National SLA - with Backup Options.docx'
)

$ErrorActionPreference = 'Stop'
$WNS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'

function Esc([string]$s) {
    return $s.Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;')
}

$RPR = '<w:rPr><w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman"/><w:sz w:val="22"/><w:szCs w:val="22"/></w:rPr>'
$RPRB = '<w:rPr><w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman"/><w:b/><w:sz w:val="22"/><w:szCs w:val="22"/></w:rPr>'

function BodyPara([string]$text, [string]$extraPPr = '') {
    return '<w:p><w:pPr><w:pStyle w:val="EndnoteText"/><w:ind w:left="792"/><w:jc w:val="both"/>' + $RPR + $extraPPr + '</w:pPr>' +
           '<w:r>' + $RPR + '<w:t xml:space="preserve">' + (Esc $text) + '</w:t></w:r></w:p>'
}

function FlatPara([string]$text, [bool]$bold = $false) {
    $r = if ($bold) { $RPRB } else { $RPR }
    return '<w:p><w:pPr>' + $r + '</w:pPr><w:r>' + $r + '<w:t xml:space="preserve">' + (Esc $text) + '</w:t></w:r></w:p>'
}

function HeadingPara([string]$text) {
    return '<w:p><w:pPr><w:pStyle w:val="Heading2"/>' + $RPRB + '</w:pPr>' +
           '<w:r>' + $RPRB + '<w:t xml:space="preserve">' + (Esc $text) + '</w:t></w:r></w:p>'
}

function CellPara([string]$text, [bool]$bold, [int]$width) {
    $r = if ($bold) { $RPRB } else { $RPR }
    return '<w:tc><w:tcPr><w:tcW w:w="' + $width + '" w:type="dxa"/><w:shd w:val="clear" w:color="auto" w:fill="auto"/></w:tcPr>' +
           '<w:p><w:pPr><w:pStyle w:val="BodyText0"/>' + $r + '</w:pPr><w:r>' + $r +
           '<w:t xml:space="preserve">' + (Esc $text) + '</w:t></w:r></w:p></w:tc>'
}

$col1 = 1900; $col2 = 5440; $col3 = 2100

function TableRow([string]$a, [string]$b, [string]$c, [bool]$bold, [int]$h) {
    return '<w:tr><w:trPr><w:trHeight w:val="' + $h + '"/><w:jc w:val="center"/></w:trPr>' +
           (CellPara $a $bold $col1) + (CellPara $b $bold $col2) + (CellPara $c $bold $col3) + '</w:tr>'
}

$tbl = '<w:tbl><w:tblPr><w:tblW w:w="0" w:type="auto"/><w:jc w:val="center"/><w:tblBorders>' +
       '<w:top w:val="single" w:sz="4" w:space="0" w:color="auto"/>' +
       '<w:left w:val="single" w:sz="4" w:space="0" w:color="auto"/>' +
       '<w:bottom w:val="single" w:sz="4" w:space="0" w:color="auto"/>' +
       '<w:right w:val="single" w:sz="4" w:space="0" w:color="auto"/>' +
       '<w:insideH w:val="single" w:sz="4" w:space="0" w:color="auto"/>' +
       '<w:insideV w:val="single" w:sz="4" w:space="0" w:color="auto"/>' +
       '</w:tblBorders><w:tblLook w:val="04A0" w:firstRow="1" w:lastRow="0" w:firstColumn="1" w:lastColumn="0" w:noHBand="0" w:noVBand="1"/></w:tblPr>' +
       '<w:tblGrid><w:gridCol w:w="' + $col1 + '"/><w:gridCol w:w="' + $col2 + '"/><w:gridCol w:w="' + $col3 + '"/></w:tblGrid>' +
       (TableRow 'Option' 'What is included, retention and recovery objective' 'Annual cost (KES, excl. VAT)' $true 400) +
       (TableRow 'Option A - Local (on-site) backup' `
            'Daily full backup of the databases, application configurations, application binaries and integration logs to a dedicated backup device at Mwalimu National’s premises, with a weekly copy kept at a second secured location on site. Retention 14 days; monthly restore test; RPO 24 hours, RTO 8 business hours.' `
            '150,000.00' $false 900) +
       (TableRow 'Option B - Offsite (cloud) backup (recommended)' `
            'Daily incremental and weekly full backups of the same data set, encrypted with AES-256 at rest and in transit, replicated to an offsite data centre in Kenya. Includes up to 100 GB of backup storage. Retention 30 days plus 12 monthly archives; monthly restore test; RPO 24 hours, RTO 6 business hours.' `
            '300,000.00' $false 900) +
       (TableRow 'Option C - Hybrid backup and disaster recovery' `
            'Options A and B combined, with incremental replication every four (4) hours, quarterly documented disaster recovery testing with failover assistance, and priority restoration. Includes up to 250 GB of backup storage. Retention 90 days plus 12 monthly and one annual archive; RPO 4 hours, RTO 4 business hours.' `
            '540,000.00' $false 900) +
       '</w:tbl>'

$section = @(
    (HeadingPara ' Backup Services and Options'),
    (BodyPara 'TrimLine Systems & Solutions shall provide backup services for the systems in scope of this Agreement, namely the ATM Bridge and Go Mobile integration application servers, databases, application configurations and associated logs, in accordance with the option selected by Mwalimu National in the table below. Backup services are provided in addition to the support services set out in clause 4.1.'),
    (BodyPara 'Mwalimu National shall select one (1) of the following options in writing upon execution of this Agreement. Where no option is selected, Option B shall apply.'),
    $tbl,
    (BodyPara 'The costs in the table above are exclusive of VAT and of any third-party storage charges in excess of the volumes included in the selected option.'),
    (BodyPara '4.7.1 Backup frequency, retention and recovery objectives shall be as stated for the selected option in the table above.'),
    (BodyPara '4.7.2 All backup data, media and logs shall remain the sole property of Mwalimu National. TrimLine Systems & Solutions holds them in custody only and shall return them, or certify their secure destruction, within fourteen (14) days of termination of this Agreement.'),
    (BodyPara '4.7.3 All backup data shall be encrypted in transit and at rest, and access shall be restricted to named TrimLine Systems & Solutions engineers. Backup and restore activity logs shall be availed to Mwalimu National monthly and upon request.'),
    (BodyPara '4.7.4 TrimLine Systems & Solutions shall notify Mwalimu National within four (4) business hours of any failed, partial or skipped backup. Three (3) consecutive backup failures shall be treated as a High priority incident under clause 4.6.'),
    (BodyPara '4.7.5 Restoration of data held within the retention period of the selected option is included in the annual cost of that option. Restores requested outside the retention period, and bulk recoveries following a disaster, shall be charged at the agreed professional services rate.'),
    (BodyPara '4.7.6 TrimLine Systems & Solutions shall carry out the restore tests stated for the selected option and shall share the test report with Mwalimu National.'),
    (BodyPara '4.7.7 Backup storage in excess of the volume included in the selected option shall be billed at KES 4,500 per 50 GB per month, or at such other rate as the parties may agree in writing.'),
    (BodyPara '4.7.8 Mwalimu National may move from one option to another on thirty (30) days’ written notice, in which case the fees shall be pro-rated from the effective date of the change.'),
    (BodyPara '4.7.9 The cost of the selected option shall be invoiced together with the support fees set out in clause 5, shall attract VAT at the prevailing rate, and shall be paid on the same terms as those support fees.'),
    (BodyPara '4.7.10 Personal data contained in backups shall be handled in accordance with the Data Protection Act, 2019 and with the confidentiality provisions of this Agreement. Offsite copies shall be stored within Kenya unless otherwise agreed in writing.'),
    (BodyPara '4.7.11 Backup services cover only the systems listed in this clause. Data held in third-party, core banking or SACCO-owned systems that fall outside the agreed scope shall be backed up by Mwalimu National or its other service providers.')
)

$scopeItem = FlatPara '4.1.6 Backup and data recovery services (see clause 4.7)'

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

function Get-ParaText($p, $ns) {
    return (($p.SelectNodes('.//w:t', $ns) | ForEach-Object { $_.InnerText }) -join '')
}

function New-Fragment([string[]]$frags) {
    $wrapper = '<root xmlns:w="' + $WNS + '">' + ($frags -join '') + '</root>'
    $tmp = New-Object System.Xml.XmlDocument
    $tmp.PreserveWhitespace = $true
    $tmp.LoadXml($wrapper)
    return $tmp.DocumentElement
}

# 1) add 4.1.6 to the Service Scope list, right after "Monthly system health check"
$scopeAnchor = $null
foreach ($p in $body.SelectNodes('w:p', $ns)) {
    if ((Get-ParaText $p $ns) -match 'Monthly system health check') { $scopeAnchor = $p; break }
}
if (-not $scopeAnchor) { throw 'Could not find the "Monthly system health check" paragraph.' }

$frag = New-Fragment @($scopeItem)
foreach ($n in @($frag.ChildNodes)) {
    $scopeAnchor.ParentNode.InsertAfter($doc.ImportNode($n, $true), $scopeAnchor)
}

# 2) insert the new backup section immediately before the "5. Payments" heading
$payAnchor = $null
foreach ($p in $body.SelectNodes('w:p', $ns)) {
    if ((Get-ParaText $p $ns) -match '^\s*5\.\s*Payments') { $payAnchor = $p; break }
}
if (-not $payAnchor) { throw 'Could not find the "5. Payments" heading.' }

$frag2 = New-Fragment $section
foreach ($n in @($frag2.ChildNodes)) {
    $payAnchor.ParentNode.InsertBefore($doc.ImportNode($n, $true), $payAnchor)
}

# --- write back ---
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

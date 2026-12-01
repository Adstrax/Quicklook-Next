param(
    [string]$Destination = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Test')
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$directories = @(
    'SVGA',
    'SVG',
    'Images',
    'Cursor',
    'Video',
    'Archives',
    'Office'
)

foreach ($directory in $directories) {
    New-Item -ItemType Directory -Path (Join-Path $Destination $directory) -Force | Out-Null
}

$python = (Get-Command python -ErrorAction Stop).Source
& $python (Join-Path $PSScriptRoot 'qkn_test_media.py') $Destination
if ($LASTEXITCODE -ne 0) {
    throw "Test image generation failed with exit code $LASTEXITCODE."
}

$svgSamples = @{
    'normal-svg.svg' = @'
<svg xmlns="http://www.w3.org/2000/svg" width="900" height="560" viewBox="0 0 900 560">
  <defs>
    <linearGradient id="bg" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="#14213d"/>
      <stop offset="1" stop-color="#219ebc"/>
    </linearGradient>
  </defs>
  <rect width="900" height="560" fill="url(#bg)"/>
  <circle cx="240" cy="260" r="120" fill="#ffb703"/>
  <path d="M390 400 L510 130 L630 400 Z" fill="#8ecae6" stroke="#fff" stroke-width="8"/>
  <text x="450" y="500" fill="#fff" font-family="Segoe UI, sans-serif" font-size="42" text-anchor="middle">QuickLook-Next SVG Test</text>
</svg>
'@
    'thin-horizontal.svg' = @'
<svg xmlns="http://www.w3.org/2000/svg" width="1800" height="120" viewBox="0 0 1800 120">
  <rect width="1800" height="120" fill="#14213d"/>
  <path d="M0 60 H1800" stroke="#ffb703" stroke-width="12"/>
  <g fill="#8ecae6">
    <circle cx="180" cy="60" r="38"/><circle cx="600" cy="60" r="38"/>
    <circle cx="1020" cy="60" r="38"/><circle cx="1440" cy="60" r="38"/>
  </g>
</svg>
'@
    'thin-vertical.svg' = @'
<svg xmlns="http://www.w3.org/2000/svg" width="120" height="1800" viewBox="0 0 120 1800">
  <rect width="120" height="1800" fill="#14213d"/>
  <path d="M60 0 V1800" stroke="#ffb703" stroke-width="12"/>
  <g fill="#8ecae6">
    <circle cx="60" cy="180" r="38"/><circle cx="60" cy="600" r="38"/>
    <circle cx="60" cy="1020" r="38"/><circle cx="60" cy="1440" r="38"/>
  </g>
</svg>
'@
    'interaction-canvas.svg' = @'
<svg xmlns="http://www.w3.org/2000/svg" width="320" height="180" viewBox="0 0 320 180">
  <rect width="320" height="180" rx="18" fill="#219ebc"/>
  <text x="160" y="78" fill="white" font-family="Segoe UI, sans-serif" font-size="24" text-anchor="middle">SVG interaction</text>
  <text x="160" y="116" fill="#fff3b0" font-family="Segoe UI, sans-serif" font-size="17" text-anchor="middle">Wheel outside / double-click</text>
</svg>
'@
    'malformed.svg' = @'
<svg xmlns="http://www.w3.org/2000/svg" width="200" height="120">
  <rect width="200" height="120" fill="#14213d">
</svg>
'@
}

foreach ($entry in $svgSamples.GetEnumerator()) {
    Set-Content -Path (Join-Path (Join-Path $Destination 'SVG') $entry.Key) `
        -Value $entry.Value -Encoding utf8NoBOM
}

function Get-SvgaSample {
    param(
        [string]$RemotePath,
        [string]$FileName
    )

    $destinationPath = Join-Path (Join-Path $Destination 'SVGA') $FileName
    if (Test-Path -LiteralPath $destinationPath -PathType Leaf) {
        $existing = Get-Item -LiteralPath $destinationPath
        if ($existing.Length -gt 0) {
            Write-Verbose "Reusing existing SVGA sample: $FileName"
            return
        }
    }

    $downloadUrl = "https://raw.githubusercontent.com/svga/SVGAPlayer-Web/master/$RemotePath"
    $temporaryPath = "$destinationPath.download"
    try {
        Invoke-WebRequest -Uri $downloadUrl -OutFile $temporaryPath
        if ((Get-Item -LiteralPath $temporaryPath).Length -eq 0) {
            throw "The downloaded SVGA sample is empty."
        }

        Move-Item -LiteralPath $temporaryPath -Destination $destinationPath -Force
    }
    catch {
        Write-Warning "Could not refresh SVGA sample '$FileName': $($_.Exception.Message)"
    }
    finally {
        Remove-Item -LiteralPath $temporaryPath -Force -ErrorAction SilentlyContinue
    }
}

Get-SvgaSample -RemotePath 'tests/samples/matteBitmap_1.x.svga' -FileName 'SVGA-1.x-matteBitmap.svga'
Get-SvgaSample -RemotePath 'tests/samples/HamburgerArrow.svga' -FileName 'SVGA-2.x-HamburgerArrow.svga'

$cursorSource = Join-Path $env:WINDIR 'Cursors'
Copy-Item -LiteralPath (Join-Path $cursorSource 'aero_arrow.cur') `
    -Destination (Join-Path (Join-Path $Destination 'Cursor') 'windows-aero-arrow.cur') -Force
Copy-Item -LiteralPath (Join-Path $cursorSource 'aero_busy.ani') `
    -Destination (Join-Path (Join-Path $Destination 'Cursor') 'windows-aero-busy.ani') -Force

$ffmpeg = (Get-Command ffmpeg -ErrorAction Stop).Source
& $ffmpeg -hide_banner -loglevel error -y `
    -f lavfi -i 'testsrc2=size=960x540:rate=30' `
    -f lavfi -i 'sine=frequency=440:sample_rate=48000' `
    -t 6 -c:v libx264 -preset veryfast -pix_fmt yuv420p -c:a aac -b:a 96k `
    (Join-Path (Join-Path $Destination 'Video') 'video-h264-aac.mp4')
if ($LASTEXITCODE -ne 0) {
    throw "Video generation failed with exit code $LASTEXITCODE."
}

$archiveDirectory = Join-Path $Destination 'Archives'

function Add-ZipTextEntry {
    param(
        [IO.Compression.ZipArchive]$Archive,
        [string]$Name,
        [string]$Content
    )

    $entry = $Archive.CreateEntry($Name, [IO.Compression.CompressionLevel]::Fastest)
    $writer = [IO.StreamWriter]::new(
        $entry.Open(),
        [Text.UTF8Encoding]::new($false))
    try {
        $writer.Write($Content)
    }
    finally {
        $writer.Dispose()
    }
}

function Add-ZipBytesEntry {
    param(
        [IO.Compression.ZipArchive]$Archive,
        [string]$Name,
        [byte[]]$Content
    )

    $entry = $Archive.CreateEntry($Name, [IO.Compression.CompressionLevel]::Fastest)
    $stream = $entry.Open()
    try {
        $stream.Write($Content, 0, $Content.Length)
    }
    finally {
        $stream.Dispose()
    }
}

function New-TestZip {
    param(
        [string]$Path,
        [scriptblock]$Populate
    )

    $stream = [IO.File]::Create($Path)
    $archive = [IO.Compression.ZipArchive]::new(
        $stream,
        [IO.Compression.ZipArchiveMode]::Create)
    try {
        & $Populate $archive
    }
    finally {
        $archive.Dispose()
        $stream.Dispose()
    }
}

New-TestZip (Join-Path $archiveDirectory 'normal.zip') {
    param($archive)
    Add-ZipTextEntry $archive 'README.txt' 'QuickLook-Next normal archive preview test.'
    Add-ZipTextEntry $archive 'documents/architecture.md' '# Architecture`n`nArchive preview test.'
    Add-ZipTextEntry $archive 'images/color.svg' '<svg xmlns="http://www.w3.org/2000/svg" width="320" height="180"><rect width="320" height="180" fill="#219ebc"/></svg>'
}

$innerArchivePath = Join-Path $archiveDirectory 'inner-source.zip'
New-TestZip $innerArchivePath {
    param($archive)
    Add-ZipTextEntry $archive 'inside-nested.txt' 'Nested archive content is readable.'
}
$innerArchiveBytes = [IO.File]::ReadAllBytes($innerArchivePath)

New-TestZip (Join-Path $archiveDirectory 'nested-archives.zip') {
    param($archive)
    Add-ZipTextEntry $archive 'outer.txt' 'Select level-one/inner.zip next.'
    $entry = $archive.CreateEntry('level-one/inner.zip', [IO.Compression.CompressionLevel]::Fastest)
    $output = $entry.Open()
    try {
        $output.Write($innerArchiveBytes, 0, $innerArchiveBytes.Length)
    }
    finally {
        $output.Dispose()
    }
}

Remove-Item -LiteralPath $innerArchivePath -Force

New-TestZip (Join-Path $archiveDirectory 'duplicate-paths.zip') {
    param($archive)
    Add-ZipTextEntry $archive 'duplicate.txt' 'first copy'
    Add-ZipTextEntry $archive 'duplicate.txt' 'second copy'
    Add-ZipTextEntry $archive 'valid.txt' 'the archive remains usable'
}

New-TestZip (Join-Path $archiveDirectory 'unusual-paths.zip') {
    param($archive)
    Add-ZipTextEntry $archive 'folder/bad:name?.txt' 'Windows-invalid characters inside the archive.'
    Add-ZipTextEntry $archive '../CON.txt' 'Path traversal and reserved device name test.'
    Add-ZipTextEntry $archive 'normal/path.txt' 'Control file.'
}

$deepPath = (1..32 | ForEach-Object { "level-$_" }) -join '/'
New-TestZip (Join-Path $archiveDirectory 'deep-tree.zip') {
    param($archive)
    Add-ZipTextEntry $archive "$deepPath/deep-file.txt" 'Deep tree navigation test.'
}

Set-Content -LiteralPath (Join-Path $archiveDirectory 'damaged.zip') `
    -Value 'This is not a ZIP archive.' -Encoding utf8NoBOM

New-TestZip (Join-Path $archiveDirectory 'truncated-source.zip') {
    param($archive)
    Add-ZipTextEntry $archive 'large-entry.txt' ('Archive data ' * 20000)
    Add-ZipTextEntry $archive 'second-entry.txt' 'Second entry.'
}
$truncatedSource = Join-Path $archiveDirectory 'truncated-source.zip'
$truncatedBytes = [IO.File]::ReadAllBytes($truncatedSource)
[IO.File]::WriteAllBytes(
    (Join-Path $archiveDirectory 'truncated.zip'),
    $truncatedBytes[0..([Math]::Floor($truncatedBytes.Length / 2))])
Remove-Item -LiteralPath $truncatedSource -Force

New-TestZip (Join-Path $archiveDirectory 'empty-file.zip') {
    param($archive)
    Add-ZipTextEntry $archive 'empty.txt' ''
    Add-ZipTextEntry $archive 'control.txt' 'Control content.'
}

$officeDirectory = Join-Path $Destination 'Office'
$wordDocument = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
  <w:body>
    <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>Office preview test</w:t></w:r></w:p>
    <w:p><w:r><w:t>This is a readable Word document generated for QuickLook-Next.</w:t></w:r></w:p>
    <w:sectPr><w:pgSz w:w="12240" w:h="15840"/></w:sectPr>
  </w:body>
</w:document>
'@

New-TestZip (Join-Path $officeDirectory 'valid-minimal.docx') {
    param($archive)
    Add-ZipTextEntry $archive 'word/document.xml' $wordDocument
}

New-TestZip (Join-Path $officeDirectory 'chart.docx') {
    param($archive)
    Add-ZipTextEntry $archive 'word/document.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:document
    xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"
    xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
  <w:body>
    <w:p><w:r><w:t>Word chart preview test</w:t></w:r></w:p>
    <w:p><w:r><w:drawing><wp:inline>
      <wp:extent cx="6096000" cy="3429000"/>
      <a:graphic><a:graphicData
          uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
        <c:chart r:id="rId1"/>
      </a:graphicData></a:graphic>
    </wp:inline></w:drawing></w:r></w:p>
    <w:sectPr><w:pgSz w:w="12240" w:h="15840"/></w:sectPr>
  </w:body>
</w:document>
'@
    Add-ZipTextEntry $archive 'word/_rels/document.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
      Target="charts/chart1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'word/charts/chart1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<c:chartSpace
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <c:chart>
    <c:title><c:tx><c:rich><a:bodyPr/>
      <a:p><a:r><a:t>Quarterly result</a:t></a:r></a:p>
    </c:rich></c:tx></c:title>
    <c:plotArea><c:barChart>
      <c:barDir val="col"/><c:grouping val="clustered"/>
      <c:ser>
        <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Revenue</c:v></c:pt>
        </c:strCache></c:strRef></c:tx>
        <c:cat><c:strLit>
          <c:pt idx="0"><c:v>Q1</c:v></c:pt>
          <c:pt idx="1"><c:v>Q2</c:v></c:pt>
        </c:strLit></c:cat>
        <c:val><c:numLit>
          <c:pt idx="0"><c:v>10</c:v></c:pt>
          <c:pt idx="1"><c:v>14</c:v></c:pt>
        </c:numLit></c:val>
      </c:ser>
    </c:barChart></c:plotArea>
  </c:chart>
</c:chartSpace>
'@
}

New-TestZip (Join-Path $officeDirectory 'missing-image.docx') {
    param($archive)
    Add-ZipTextEntry $archive 'word/document.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:document
    xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"
    xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
    xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture">
  <w:body>
    <w:p><w:r><w:t>Text remains readable when an embedded image is missing.</w:t></w:r></w:p>
    <w:p><w:r><w:drawing><wp:inline>
      <a:graphic><a:graphicData>
        <pic:pic><pic:blipFill><a:blip r:embed="rId1"/></pic:blipFill></pic:pic>
      </a:graphicData></a:graphic>
    </wp:inline></w:drawing></w:r></w:p>
    <w:sectPr><w:pgSz w:w="12240" w:h="15840"/></w:sectPr>
  </w:body>
</w:document>
'@
    Add-ZipTextEntry $archive 'word/_rels/document.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
      Target="media/missing.png"/>
</Relationships>
'@
}

New-TestZip (Join-Path $officeDirectory 'missing-document.docx') {
    param($archive)
    Add-ZipTextEntry $archive 'docProps/core.xml' '<coreProperties/>'
}

$powerPointPresentation = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:presentation
    xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <p:sldSz cx="12192000" cy="6858000"/>
  <p:sldIdLst><p:sldId id="256" r:id="rId1"/></p:sldIdLst>
</p:presentation>
'@
$powerPointSlide = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:sld
    xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <p:cSld><p:spTree>
    <p:sp>
      <p:nvSpPr><p:cNvPr id="2" name="Title"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>
      <p:spPr><a:xfrm><a:off x="914400" y="609600"/><a:ext cx="10058400" cy="1828800"/></a:xfrm></p:spPr>
      <p:txBody><a:bodyPr/><a:p><a:r><a:rPr sz="3600" b="1"/><a:t>Office preview test</a:t></a:r></a:p></p:txBody>
    </p:sp>
  </p:spTree></p:cSld>
</p:sld>
'@

New-TestZip (Join-Path $officeDirectory 'valid-minimal.pptx') {
    param($archive)
    Add-ZipTextEntry $archive 'ppt/presentation.xml' $powerPointPresentation
    Add-ZipTextEntry $archive 'ppt/_rels/presentation.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide"
      Target="slides/slide1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'ppt/slides/slide1.xml' $powerPointSlide
}

New-TestZip (Join-Path $officeDirectory 'missing-image.pptx') {
    param($archive)
    Add-ZipTextEntry $archive 'ppt/presentation.xml' $powerPointPresentation
    Add-ZipTextEntry $archive 'ppt/_rels/presentation.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide"
      Target="slides/slide1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'ppt/slides/slide1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:sld
    xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <p:cSld><p:spTree>
    <p:sp>
      <p:nvSpPr><p:cNvPr id="2" name="Text"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>
      <p:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="3000000" cy="1000000"/></a:xfrm></p:spPr>
      <p:txBody><a:bodyPr/><a:p><a:r><a:t>Missing image does not hide this text</a:t></a:r></a:p></p:txBody>
    </p:sp>
    <p:pic>
      <p:nvPicPr><p:cNvPr id="3" name="Missing"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr>
      <p:blipFill><a:blip r:embed="rId1"/></p:blipFill>
      <p:spPr><a:xfrm><a:off x="3000000" y="0"/><a:ext cx="1000000" cy="1000000"/></a:xfrm></p:spPr>
    </p:pic>
  </p:spTree></p:cSld>
</p:sld>
'@
    Add-ZipTextEntry $archive 'ppt/slides/_rels/slide1.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
      Target="../media/missing.png"/>
</Relationships>
'@
}

New-TestZip (Join-Path $officeDirectory 'missing-presentation.pptx') {
    param($archive)
    Add-ZipTextEntry $archive 'docProps/core.xml' '<coreProperties/>'
}

New-TestZip (Join-Path $officeDirectory 'valid-minimal.xlsx') {
    param($archive)
    Add-ZipTextEntry $archive '[Content_Types].xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
  <Default Extension="xml" ContentType="application/xml"/>
  <Default Extension="png" ContentType="image/png"/>
  <Override PartName="/xl/workbook.xml"
      ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
  <Override PartName="/xl/worksheets/sheet1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
  <Override PartName="/xl/drawings/drawing1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/>
  <Override PartName="/xl/charts/chart1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/>
</Types>
'@
    Add-ZipTextEntry $archive '_rels/.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"
      Target="xl/workbook.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/workbook.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<workbook
    xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <sheets>
    <sheet name="Sheet1" sheetId="1" r:id="rId1"/>
  </sheets>
</workbook>
'@
    Add-ZipTextEntry $archive 'xl/_rels/workbook.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"
      Target="worksheets/sheet1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/worksheets/sheet1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<worksheet
    xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <dimension ref="A1:C3"/>
  <sheetData>
    <row r="1">
      <c r="A1" t="inlineStr"><is><t>Office preview test</t></is></c>
      <c r="B1" t="inlineStr"><is><t>Value</t></is></c>
      <c r="C1" t="inlineStr"><is><t>Status</t></is></c>
    </row>
    <row r="2">
      <c r="A2" t="inlineStr"><is><t>Word</t></is></c>
      <c r="B2"><v>1</v></c>
      <c r="C2" t="inlineStr"><is><t>Readable</t></is></c>
    </row>
    <row r="3">
      <c r="A3" t="inlineStr"><is><t>Presentation</t></is></c>
      <c r="B3"><v>2</v></c>
      <c r="C3" t="inlineStr"><is><t>Readable</t></is></c>
    </row>
  </sheetData>
</worksheet>
'@
}

New-TestZip (Join-Path $officeDirectory 'formats.xlsx') {
    param($archive)
    Add-ZipTextEntry $archive '[Content_Types].xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
  <Default Extension="xml" ContentType="application/xml"/>
  <Default Extension="png" ContentType="image/png"/>
  <Override PartName="/xl/workbook.xml"
      ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
  <Override PartName="/xl/styles.xml"
      ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
  <Override PartName="/xl/worksheets/sheet1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
  <Override PartName="/xl/drawings/drawing1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/>
  <Override PartName="/xl/charts/chart1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/>
  <Override PartName="/xl/charts/chart2.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/>
  <Override PartName="/xl/charts/chart3.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/>
</Types>
'@
    Add-ZipTextEntry $archive '_rels/.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"
      Target="xl/workbook.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/workbook.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<workbook
    xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <sheets><sheet name="Formats" sheetId="1" r:id="rId1"/></sheets>
</workbook>
'@
    Add-ZipTextEntry $archive 'xl/_rels/workbook.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"
      Target="worksheets/sheet1.xml"/>
  <Relationship Id="rId2"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"
      Target="styles.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/styles.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
  <numFmts count="1">
    <numFmt numFmtId="164" formatCode="&quot;¥&quot;#,##0.00"/>
  </numFmts>
  <fonts count="3">
    <font><sz val="11"/><name val="Calibri"/></font>
    <font><b/><sz val="12"/><color rgb="FFFFFFFF"/><name val="Segoe UI"/></font>
    <font><i/><u/><sz val="12"/><color rgb="FF1F4E79"/><name val="Segoe UI"/></font>
  </fonts>
  <fills count="4">
    <fill><patternFill patternType="none"/></fill>
    <fill><patternFill patternType="gray125"/></fill>
    <fill><patternFill patternType="solid"><fgColor rgb="FFFFF2CC"/></patternFill></fill>
    <fill><patternFill patternType="solid"><fgColor rgb="FF1F4E79"/></patternFill></fill>
  </fills>
  <borders count="2">
    <border/>
    <border>
      <left style="thin"><color rgb="FF2E75B6"/></left>
      <right style="thin"><color rgb="FF2E75B6"/></right>
      <top style="thin"><color rgb="FF2E75B6"/></top>
      <bottom style="thin"><color rgb="FF2E75B6"/></bottom>
    </border>
  </borders>
  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
  <cellXfs count="7">
    <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
    <xf numFmtId="14" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormats="1"/>
    <xf numFmtId="10" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormats="1"/>
    <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormats="1"/>
    <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1">
      <alignment wrapText="1" vertical="top"/>
    </xf>
    <xf numFmtId="0" fontId="1" fillId="3" borderId="1" xfId="0"
        applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1">
      <alignment horizontal="center" vertical="center"/>
    </xf>
    <xf numFmtId="0" fontId="2" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
  </cellXfs>
  <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
</styleSheet>
'@
    Add-ZipTextEntry $archive 'xl/worksheets/sheet1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<worksheet
    xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <dimension ref="A1:G8"/>
  <sheetViews>
    <sheetView showGridLines="0" workbookViewId="0">
      <pane xSplit="1" ySplit="2" topLeftCell="B3" activePane="bottomRight" state="frozen"/>
    </sheetView>
  </sheetViews>
  <cols>
    <col min="1" max="1" width="24" customWidth="1" style="4"/>
    <col min="2" max="2" width="12" customWidth="1"/>
    <col min="3" max="3" width="16" customWidth="1"/>
    <col min="4" max="4" width="14" customWidth="1"/>
    <col min="5" max="5" width="14" customWidth="1"/>
    <col min="6" max="6" width="18" customWidth="1"/>
    <col min="7" max="7" width="5" hidden="1"/>
  </cols>
  <sheetData>
    <row r="1" ht="30" customHeight="1">
      <c r="A1" s="6" t="inlineStr"><is><t>Formatted workbook test</t></is></c>
    </row>
    <row r="2" s="5" customFormat="1">
      <c r="A2" t="inlineStr"><is><t>Type</t></is></c>
      <c r="B2" t="inlineStr"><is><t>Value</t></is></c>
      <c r="C2" t="inlineStr"><is><t>Date</t></is></c>
      <c r="D2" t="inlineStr"><is><t>Included</t></is></c>
      <c r="E2" t="inlineStr"><is><t>Percent</t></is></c>
      <c r="F2" t="inlineStr"><is><t>Currency</t></is></c>
      <c r="G2" t="inlineStr"><is><t>Hidden</t></is></c>
    </row>
    <row r="3">
      <c r="A3" t="inlineStr"><is><t>Date and boolean</t></is></c>
      <c r="B3"><v>10</v></c>
      <c r="C3" s="1"><v>46357</v></c>
      <c r="D3" t="b"><v>1</v></c>
      <c r="E3" s="2"><v>0.125</v></c>
      <c r="F3" s="3"><v>1234.5</v></c>
      <c r="G3" t="inlineStr"><is><t>Hidden value</t></is></c>
    </row>
    <row r="4">
      <c r="A4" t="inlineStr"><is><t>Formula</t></is></c>
      <c r="B4"><f>SUM(B2:B3)</f><v>10</v></c>
    </row>
    <row r="5">
      <c r="A5" t="inlineStr"><is><t>Escaped text</t></is></c>
      <c r="B5" t="inlineStr"><is><t>&lt;tag&gt; &amp; value</t></is></c>
    </row>
    <row r="6">
      <c r="A6" s="4" t="inlineStr"><is><t>A long cell that wraps onto several lines inside its Excel column</t></is></c>
    </row>
    <row r="7"><c r="A7" t="inlineStr"><is><t>This heading spans four columns</t></is></c></row>
    <row r="8" hidden="1">
      <c r="A8" t="inlineStr"><is><t>This hidden row should not be visible</t></is></c>
    </row>
  </sheetData>
  <mergeCells count="2">
    <mergeCell ref="A1:D1"/>
    <mergeCell ref="A7:D7"/>
  </mergeCells>
  <drawing r:id="rId1"/>
</worksheet>
'@
    Add-ZipTextEntry $archive 'xl/worksheets/_rels/sheet1.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing"
      Target="../drawings/drawing1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/drawings/drawing1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<xdr:wsDr
    xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <xdr:twoCellAnchor>
    <xdr:from><xdr:col>6</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
    <xdr:to><xdr:col>8</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>4</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
    <xdr:pic>
      <xdr:nvPicPr><xdr:cNvPr id="2" name="Embedded worksheet picture"/><xdr:cNvPicPr/>
      </xdr:nvPicPr>
      <xdr:blipFill>
        <a:blip r:embed="rId1"/>
        <a:srcRect l="10000" t="15000" r="25000" b="10000"/>
        <a:stretch><a:fillRect/></a:stretch>
      </xdr:blipFill>
      <xdr:spPr/>
    </xdr:pic>
    <xdr:clientData/>
  </xdr:twoCellAnchor>
  <xdr:twoCellAnchor>
    <xdr:from><xdr:col>6</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>5</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
    <xdr:to><xdr:col>12</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>19</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
    <xdr:graphicFrame>
      <xdr:nvGraphicFramePr><xdr:cNvPr id="3" name="Quarterly pie chart"/>
      <xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>
      <a:graphic><a:graphicData
          uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
        <c:chart r:id="rId2"/>
      </a:graphicData></a:graphic>
    </xdr:graphicFrame>
    <xdr:clientData/>
  </xdr:twoCellAnchor>
  <xdr:twoCellAnchor>
    <xdr:from><xdr:col>6</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>20</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
    <xdr:to><xdr:col>12</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>34</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
    <xdr:graphicFrame>
      <xdr:nvGraphicFramePr><xdr:cNvPr id="5" name="Stacked revenue and target"/>
      <xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>
      <a:graphic><a:graphicData
          uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
        <c:chart r:id="rId3"/>
      </a:graphicData></a:graphic>
    </xdr:graphicFrame>
    <xdr:clientData/>
  </xdr:twoCellAnchor>
  <xdr:twoCellAnchor>
    <xdr:from><xdr:col>6</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>35</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
    <xdr:to><xdr:col>12</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>49</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
    <xdr:graphicFrame>
      <xdr:nvGraphicFramePr><xdr:cNvPr id="6" name="Scatter relationship"/>
      <xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>
      <a:graphic><a:graphicData
          uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
        <c:chart r:id="rId4"/>
      </a:graphicData></a:graphic>
    </xdr:graphicFrame>
    <xdr:clientData/>
  </xdr:twoCellAnchor>
  <xdr:twoCellAnchor>
    <xdr:from><xdr:col>1</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>8</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
    <xdr:to><xdr:col>5</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>11</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
    <xdr:sp>
      <xdr:nvSpPr><xdr:cNvPr id="4" name="Worksheet note"/><xdr:cNvSpPr/></xdr:nvSpPr>
      <xdr:spPr>
        <a:xfrm rot="-480000" flipH="1"/>
        <a:solidFill><a:srgbClr val="FFF2CC"/></a:solidFill>
        <a:ln w="19050">
          <a:solidFill><a:srgbClr val="C00000"/></a:solidFill>
          <a:prstDash val="dash"/>
        </a:ln>
        <a:effectLst>
          <a:outerShdw blurRad="50800" dist="25400" dir="2700000">
            <a:srgbClr val="000000"><a:alpha val="35000"/></a:srgbClr>
          </a:outerShdw>
        </a:effectLst>
      </xdr:spPr>
      <xdr:txBody><a:bodyPr/><a:lstStyle/>
        <a:p>
          <a:pPr algn="ctr"/>
          <a:r>
            <a:rPr b="1" i="1" u="sng" sz="1600">
              <a:solidFill><a:srgbClr val="1F4E79"/></a:solidFill>
              <a:latin typeface="Consolas"/>
            </a:rPr>
            <a:t>Embedded worksheet text box</a:t>
          </a:r>
          <a:br/>
          <a:r><a:rPr u="none"/><a:t>Styled second line</a:t></a:r>
        </a:p>
      </xdr:txBody>
    </xdr:sp>
    <xdr:clientData/>
  </xdr:twoCellAnchor>
</xdr:wsDr>
'@
    Add-ZipTextEntry $archive 'xl/drawings/_rels/drawing1.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
      Target="../media/image1.png"/>
  <Relationship Id="rId2"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
      Target="../charts/chart1.xml"/>
  <Relationship Id="rId3"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
      Target="../charts/chart2.xml"/>
  <Relationship Id="rId4"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
      Target="../charts/chart3.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/charts/chart1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<c:chartSpace
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <c:chart>
    <c:title><c:tx><c:rich><a:bodyPr/>
      <a:p><a:r><a:t>Quarterly result</a:t></a:r></a:p>
    </c:rich></c:tx></c:title>
    <c:plotArea><c:pieChart>
      <c:firstSliceAng val="35"/>
      <c:ser>
        <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Revenue</c:v></c:pt>
        </c:strCache></c:strRef></c:tx>
        <c:dPt><c:idx val="0"/><c:explosion val="18"/>
          <c:spPr><a:solidFill><a:srgbClr val="2E75B6"/></a:solidFill></c:spPr>
        </c:dPt>
        <c:dPt><c:idx val="1"/><c:spPr><a:solidFill><a:srgbClr val="70AD47"/>
        </a:solidFill></c:spPr></c:dPt>
        <c:dLbls>
          <c:numFmt formatCode="0.0%" sourceLinked="0"/>
          <c:dLblPos val="outEnd"/>
          <c:showCatName val="1"/><c:showPercent val="1"/>
          <c:separator> | </c:separator>
        </c:dLbls>
        <c:cat><c:strLit>
          <c:pt idx="0"><c:v>East</c:v></c:pt>
          <c:pt idx="1"><c:v>West</c:v></c:pt>
        </c:strLit></c:cat>
        <c:val><c:numLit>
          <c:pt idx="0"><c:v>63</c:v></c:pt>
          <c:pt idx="1"><c:v>37</c:v></c:pt>
        </c:numLit></c:val>
      </c:ser>
    </c:pieChart></c:plotArea>
    <c:legend><c:legendPos val="l"/></c:legend>
  </c:chart>
</c:chartSpace>
'@
    Add-ZipTextEntry $archive 'xl/charts/chart2.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<c:chartSpace
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <c:chart>
    <c:title><c:tx><c:rich><a:bodyPr/>
      <a:p><a:r><a:t>Stacked revenue and target</a:t></a:r></a:p>
    </c:rich></c:tx></c:title>
    <c:plotArea>
      <c:barChart>
        <c:barDir val="col"/><c:grouping val="stacked"/>
        <c:axId val="501"/><c:axId val="502"/>
        <c:ser>
          <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>East</c:v></c:pt>
          </c:strCache></c:strRef></c:tx>
          <c:cat><c:strLit>
            <c:pt idx="0"><c:v>Q1</c:v></c:pt>
            <c:pt idx="1"><c:v>Q2</c:v></c:pt>
            <c:pt idx="2"><c:v>Q3</c:v></c:pt>
          </c:strLit></c:cat>
          <c:val><c:numLit>
            <c:pt idx="0"><c:v>18</c:v></c:pt>
            <c:pt idx="1"><c:v>24</c:v></c:pt>
            <c:pt idx="2"><c:v>21</c:v></c:pt>
          </c:numLit></c:val>
        </c:ser>
        <c:ser>
          <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>West</c:v></c:pt>
          </c:strCache></c:strRef></c:tx>
          <c:val><c:numLit>
            <c:pt idx="0"><c:v>12</c:v></c:pt>
            <c:pt idx="1"><c:v>16</c:v></c:pt>
            <c:pt idx="2"><c:v>19</c:v></c:pt>
          </c:numLit></c:val>
        </c:ser>
      </c:barChart>
      <c:lineChart>
        <c:grouping val="standard"/>
        <c:axId val="501"/><c:axId val="503"/>
        <c:ser>
          <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Target</c:v></c:pt>
          </c:strCache></c:strRef></c:tx>
          <c:spPr><a:solidFill><a:srgbClr val="C00000"/></a:solidFill></c:spPr>
          <c:dLbls>
            <c:numFmt formatCode="0.0" sourceLinked="0"/>
            <c:dLblPos val="t"/><c:showVal val="1"/>
          </c:dLbls>
          <c:cat><c:strLit>
            <c:pt idx="0"><c:v>Q1</c:v></c:pt>
            <c:pt idx="1"><c:v>Q2</c:v></c:pt>
            <c:pt idx="2"><c:v>Q3</c:v></c:pt>
          </c:strLit></c:cat>
          <c:val><c:numLit>
            <c:pt idx="0"><c:v>35</c:v></c:pt>
            <c:pt idx="1"><c:v>42</c:v></c:pt>
            <c:pt idx="2"><c:v>44</c:v></c:pt>
          </c:numLit></c:val>
        </c:ser>
      </c:lineChart>
      <c:catAx>
        <c:axId val="501"/>
        <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Quarter</a:t></a:r>
        </a:p></c:rich></c:tx></c:title>
      </c:catAx>
      <c:valAx>
        <c:axId val="502"/>
        <c:scaling><c:min val="0"/><c:max val="50"/></c:scaling>
        <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Revenue</a:t></a:r>
        </a:p></c:rich></c:tx></c:title>
        <c:numFmt formatCode="&quot;$&quot;#,##0" sourceLinked="0"/>
      </c:valAx>
      <c:valAx>
        <c:axId val="503"/>
        <c:scaling><c:min val="0"/><c:max val="50"/></c:scaling>
        <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Target</a:t></a:r>
        </a:p></c:rich></c:tx></c:title>
        <c:numFmt formatCode="0.0" sourceLinked="0"/>
      </c:valAx>
    </c:plotArea>
  </c:chart>
</c:chartSpace>
'@
    Add-ZipTextEntry $archive 'xl/charts/chart3.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<c:chartSpace
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <c:chart>
    <c:title><c:tx><c:rich><a:bodyPr/>
      <a:p><a:r><a:t>Scatter relationship</a:t></a:r></a:p>
    </c:rich></c:tx></c:title>
    <c:plotArea>
      <c:scatterChart>
        <c:scatterStyle val="lineMarker"/>
        <c:ser>
          <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Sample</c:v></c:pt>
          </c:strCache></c:strRef></c:tx>
          <c:spPr><a:solidFill><a:srgbClr val="70AD47"/></a:solidFill></c:spPr>
          <c:dLbls>
            <c:numFmt formatCode="0.0" sourceLinked="0"/>
            <c:dLblPos val="r"/><c:showVal val="1"/>
          </c:dLbls>
          <c:xVal><c:numLit>
            <c:pt idx="0"><c:v>1</c:v></c:pt>
            <c:pt idx="1"><c:v>2.5</c:v></c:pt>
            <c:pt idx="2"><c:v>4</c:v></c:pt>
            <c:pt idx="3"><c:v>6</c:v></c:pt>
          </c:numLit></c:xVal>
          <c:yVal><c:numLit>
            <c:pt idx="0"><c:v>3</c:v></c:pt>
            <c:pt idx="1"><c:v>7</c:v></c:pt>
            <c:pt idx="2"><c:v>6</c:v></c:pt>
            <c:pt idx="3"><c:v>12</c:v></c:pt>
          </c:numLit></c:yVal>
          <c:trendline>
            <c:trendlineType val="linear"/>
            <c:trendlineLbl><c:numFmt formatCode="0.0" sourceLinked="0"/></c:trendlineLbl>
          </c:trendline>
        </c:ser>
      </c:scatterChart>
      <c:valAx>
        <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Input</a:t></a:r>
        </a:p></c:rich></c:tx></c:title>
      </c:valAx>
      <c:valAx>
        <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Output</a:t></a:r>
        </a:p></c:rich></c:tx></c:title>
      </c:valAx>
    </c:plotArea>
  </c:chart>
</c:chartSpace>
'@
    Add-ZipBytesEntry $archive 'xl/media/image1.png' ([Convert]::FromBase64String(
        'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII='))
}

New-TestZip (Join-Path $officeDirectory 'advanced-charts.xlsx') {
    param($archive)
    Add-ZipTextEntry $archive '[Content_Types].xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
  <Default Extension="xml" ContentType="application/xml"/>
  <Override PartName="/xl/workbook.xml"
      ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
  <Override PartName="/xl/worksheets/sheet1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
  <Override PartName="/xl/drawings/drawing1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/>
  <Override PartName="/xl/charts/chart1.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/>
  <Override PartName="/xl/charts/chart2.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/>
  <Override PartName="/xl/charts/chart3.xml"
      ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/>
</Types>
'@
    Add-ZipTextEntry $archive '_rels/.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"
      Target="xl/workbook.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/workbook.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<workbook
    xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <sheets><sheet name="Advanced charts" sheetId="1" r:id="rId1"/></sheets>
</workbook>
'@
    Add-ZipTextEntry $archive 'xl/_rels/workbook.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"
      Target="worksheets/sheet1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/worksheets/sheet1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<worksheet
    xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <dimension ref="A1:H40"/>
  <sheetData>
    <row r="1"><c r="A1" t="inlineStr"><is><t>Advanced Office chart renderer</t></is></c></row>
    <row r="2"><c r="A2" t="inlineStr"><is><t>Charts below share the Word, Excel and PowerPoint renderer.</t></is></c></row>
  </sheetData>
  <drawing r:id="rId1"/>
</worksheet>
'@
    Add-ZipTextEntry $archive 'xl/worksheets/_rels/sheet1.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing"
      Target="../drawings/drawing1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/drawings/drawing1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<xdr:wsDr
    xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <xdr:twoCellAnchor>
    <xdr:from><xdr:col>1</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>3</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
    <xdr:to><xdr:col>9</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>20</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
    <xdr:graphicFrame>
      <xdr:nvGraphicFramePr><xdr:cNvPr id="2" name="Bubble and trendline"/>
      <xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>
      <a:graphic><a:graphicData
          uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
        <c:chart r:id="rId1"/>
      </a:graphicData></a:graphic>
    </xdr:graphicFrame>
    <xdr:clientData/>
  </xdr:twoCellAnchor>
  <xdr:twoCellAnchor>
    <xdr:from><xdr:col>1</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>21</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
    <xdr:to><xdr:col>9</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>38</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
    <xdr:graphicFrame>
      <xdr:nvGraphicFramePr><xdr:cNvPr id="3" name="Radar chart"/>
      <xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>
      <a:graphic><a:graphicData
          uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
        <c:chart r:id="rId2"/>
      </a:graphicData></a:graphic>
    </xdr:graphicFrame>
    <xdr:clientData/>
  </xdr:twoCellAnchor>
  <xdr:twoCellAnchor>
    <xdr:from><xdr:col>9</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>3</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
    <xdr:to><xdr:col>17</xdr:col><xdr:colOff>0</xdr:colOff>
      <xdr:row>20</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
    <xdr:graphicFrame>
      <xdr:nvGraphicFramePr><xdr:cNvPr id="4" name="Doughnut chart"/>
      <xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>
      <a:graphic><a:graphicData
          uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
        <c:chart r:id="rId3"/>
      </a:graphicData></a:graphic>
    </xdr:graphicFrame>
    <xdr:clientData/>
  </xdr:twoCellAnchor>
</xdr:wsDr>
'@
    Add-ZipTextEntry $archive 'xl/drawings/_rels/drawing1.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
      Target="../charts/chart1.xml"/>
  <Relationship Id="rId2"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
      Target="../charts/chart2.xml"/>
  <Relationship Id="rId3"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
      Target="../charts/chart3.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'xl/charts/chart1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<c:chartSpace
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <c:spPr><a:solidFill><a:srgbClr val="F7FAFC"/></a:solidFill></c:spPr>
  <c:chart>
    <c:title><c:tx><c:rich><a:bodyPr/>
      <a:p><a:r><a:t>Bubble size and trendlines</a:t></a:r></a:p>
    </c:rich></c:tx></c:title>
    <c:plotArea>
      <c:bubbleChart>
        <c:ser>
          <c:tx><c:v>Campaigns</c:v></c:tx>
          <c:dLbls><c:dLblPos val="r"/><c:showVal val="1"/></c:dLbls>
          <c:xVal><c:numLit>
            <c:pt idx="0"><c:v>1</c:v></c:pt><c:pt idx="1"><c:v>2.5</c:v></c:pt>
            <c:pt idx="2"><c:v>4</c:v></c:pt><c:pt idx="3"><c:v>6</c:v></c:pt>
          </c:numLit></c:xVal>
          <c:yVal><c:numLit>
            <c:pt idx="0"><c:v>3</c:v></c:pt><c:pt idx="1"><c:v>7</c:v></c:pt>
            <c:pt idx="2"><c:v>6</c:v></c:pt><c:pt idx="3"><c:v>12</c:v></c:pt>
          </c:numLit></c:yVal>
          <c:bubbleSize><c:numLit>
            <c:pt idx="0"><c:v>5</c:v></c:pt><c:pt idx="1"><c:v>12</c:v></c:pt>
            <c:pt idx="2"><c:v>20</c:v></c:pt><c:pt idx="3"><c:v>9</c:v></c:pt>
          </c:numLit></c:bubbleSize>
          <c:trendline><c:trendlineType val="linear"/></c:trendline>
          <c:trendline>
            <c:trendlineType val="movingAvg"/><c:period val="2"/>
          </c:trendline>
        </c:ser>
      </c:bubbleChart>
      <c:valAx>
        <c:title><c:tx><c:rich><a:bodyPr/>
          <a:p><a:r><a:t>Input</a:t></a:r></a:p>
        </c:rich></c:tx></c:title>
        <c:majorGridlines/>
      </c:valAx>
      <c:valAx>
        <c:title><c:tx><c:rich><a:bodyPr/>
          <a:p><a:r><a:t>Output</a:t></a:r></a:p>
        </c:rich></c:tx></c:title>
        <c:majorGridlines/>
      </c:valAx>
    </c:plotArea>
    <c:legend><c:legendPos val="b"/></c:legend>
  </c:chart>
</c:chartSpace>
'@
    Add-ZipTextEntry $archive 'xl/charts/chart2.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<c:chartSpace
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <c:chart>
    <c:title><c:tx><c:rich><a:bodyPr/>
      <a:p><a:r><a:t>Radar comparison</a:t></a:r></a:p>
    </c:rich></c:tx></c:title>
    <c:plotArea><c:radarChart>
      <c:radarStyle val="marker"/>
      <c:ser>
        <c:tx><c:v>Current</c:v></c:tx>
        <c:cat><c:strLit>
          <c:pt idx="0"><c:v>Speed</c:v></c:pt><c:pt idx="1"><c:v>Quality</c:v></c:pt>
          <c:pt idx="2"><c:v>Value</c:v></c:pt><c:pt idx="3"><c:v>Support</c:v></c:pt>
        </c:strLit></c:cat>
        <c:val><c:numLit>
          <c:pt idx="0"><c:v>8</c:v></c:pt><c:pt idx="1"><c:v>6</c:v></c:pt>
          <c:pt idx="2"><c:v>7</c:v></c:pt><c:pt idx="3"><c:v>5</c:v></c:pt>
        </c:numLit></c:val>
      </c:ser>
      <c:ser>
        <c:tx><c:v>Target</c:v></c:tx>
        <c:val><c:numLit>
          <c:pt idx="0"><c:v>7</c:v></c:pt><c:pt idx="1"><c:v>8</c:v></c:pt>
          <c:pt idx="2"><c:v>6</c:v></c:pt><c:pt idx="3"><c:v>7</c:v></c:pt>
        </c:numLit></c:val>
      </c:ser>
    </c:radarChart></c:plotArea>
    <c:legend><c:legendPos val="r"/></c:legend>
  </c:chart>
</c:chartSpace>
'@
    Add-ZipTextEntry $archive 'xl/charts/chart3.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<c:chartSpace
    xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <c:chart>
    <c:title><c:tx><c:rich><a:bodyPr/>
      <a:p><a:r><a:t>Doughnut with exploded slice</a:t></a:r></a:p>
    </c:rich></c:tx></c:title>
    <c:plotArea><c:doughnutChart>
      <c:firstSliceAng val="25"/><c:holeSize val="65"/>
      <c:ser>
        <c:tx><c:v>Share</c:v></c:tx>
        <c:dPt><c:idx val="0"/><c:explosion val="14"/></c:dPt>
        <c:dLbls><c:showCatName val="1"/><c:showPercent val="1"/></c:dLbls>
        <c:cat><c:strLit>
          <c:pt idx="0"><c:v>Desktop</c:v></c:pt>
          <c:pt idx="1"><c:v>Mobile</c:v></c:pt>
          <c:pt idx="2"><c:v>Tablet</c:v></c:pt>
        </c:strLit></c:cat>
        <c:val><c:numLit>
          <c:pt idx="0"><c:v>55</c:v></c:pt><c:pt idx="1"><c:v>30</c:v></c:pt>
          <c:pt idx="2"><c:v>15</c:v></c:pt>
        </c:numLit></c:val>
      </c:ser>
    </c:doughnutChart></c:plotArea>
    <c:legend><c:legendPos val="b"/></c:legend>
  </c:chart>
</c:chartSpace>
'@
}

New-TestZip (Join-Path $officeDirectory 'smartart-data-fallback.pptx') {
    param($archive)
    Add-ZipTextEntry $archive 'ppt/presentation.xml' $powerPointPresentation
    Add-ZipTextEntry $archive 'ppt/_rels/presentation.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide"
      Target="slides/slide1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'ppt/slides/slide1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:sld
    xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <p:cSld><p:spTree>
    <p:sp>
      <p:nvSpPr><p:cNvPr id="2" name="Title"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>
      <p:spPr><a:xfrm><a:off x="914400" y="457200"/><a:ext cx="10058400" cy="914400"/></a:xfrm></p:spPr>
      <p:txBody><a:bodyPr/><a:p><a:r><a:rPr sz="3200" b="1"/>
        <a:t>SmartArt data fallback</a:t></a:r></a:p></p:txBody>
    </p:sp>
    <p:graphicFrame>
      <p:nvGraphicFramePr><p:cNvPr id="3" name="Data-only SmartArt"/>
      <p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>
      <p:xfrm><a:off x="914400" y="1828800"/><a:ext cx="10058400" cy="3657600"/></p:xfrm>
      <a:graphic><a:graphicData
          uri="http://schemas.openxmlformats.org/drawingml/2006/diagram">
        <dgm:relIds xmlns:dgm="http://schemas.openxmlformats.org/drawingml/2006/diagram"
            r:dm="rId1"/>
      </a:graphicData></a:graphic>
    </p:graphicFrame>
  </p:spTree></p:cSld>
</p:sld>
'@
    Add-ZipTextEntry $archive 'ppt/slides/_rels/slide1.xml.rels' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1"
      Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramData"
      Target="../diagrams/data1.xml"/>
</Relationships>
'@
    Add-ZipTextEntry $archive 'ppt/diagrams/data1.xml' @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<dgm:dataModel
    xmlns:dgm="http://schemas.openxmlformats.org/drawingml/2006/diagram"
    xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
  <dgm:ptLst>
    <dgm:pt type="doc"><dgm:prSet/></dgm:pt>
    <dgm:pt type="node"><dgm:t><a:p><a:r><a:t>Strategy</a:t></a:r></a:p></dgm:t></dgm:pt>
    <dgm:pt type="node"><dgm:t><a:p><a:r><a:t>Design</a:t></a:r></a:p></dgm:t></dgm:pt>
    <dgm:pt type="node"><dgm:t><a:p><a:r><a:t>Delivery</a:t></a:r></a:p></dgm:t></dgm:pt>
    <dgm:pt type="node"><dgm:t><a:p><a:r><a:t>Review</a:t></a:r></a:p></dgm:t></dgm:pt>
  </dgm:ptLst>
</dgm:dataModel>
'@
}

New-TestZip (Join-Path $officeDirectory 'missing-workbook.xlsx') {
    param($archive)
    Add-ZipTextEntry $archive 'docProps/core.xml' '<coreProperties/>'
}

Set-Content -LiteralPath (Join-Path $officeDirectory 'damaged.docx') `
    -Value 'This is not an OOXML Word package.' -Encoding utf8NoBOM
Set-Content -LiteralPath (Join-Path $officeDirectory 'damaged.pptx') `
    -Value 'This is not an OOXML PowerPoint package.' -Encoding utf8NoBOM
Set-Content -LiteralPath (Join-Path $officeDirectory 'damaged.xlsx') `
    -Value 'This is not an OOXML Excel workbook.' -Encoding utf8NoBOM

$validDocx = Join-Path $officeDirectory 'valid-minimal.docx'
$validPptx = Join-Path $officeDirectory 'valid-minimal.pptx'
$validXlsx = Join-Path $officeDirectory 'valid-minimal.xlsx'
$docxBytes = [IO.File]::ReadAllBytes($validDocx)
$pptxBytes = [IO.File]::ReadAllBytes($validPptx)
$xlsxBytes = [IO.File]::ReadAllBytes($validXlsx)
[IO.File]::WriteAllBytes(
    (Join-Path $officeDirectory 'truncated.docx'),
    $docxBytes[0..([Math]::Floor($docxBytes.Length / 2))])
[IO.File]::WriteAllBytes(
    (Join-Path $officeDirectory 'truncated.pptx'),
    $pptxBytes[0..([Math]::Floor($pptxBytes.Length / 2))])
[IO.File]::WriteAllBytes(
    (Join-Path $officeDirectory 'truncated.xlsx'),
    $xlsxBytes[0..([Math]::Floor($xlsxBytes.Length / 2))])

$readme = @"
QuickLook-Next 功能测试文件
生成时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')

SVGA
- SVGA-1.x-matteBitmap.svga：SVGA 1.x（ZIP 结构）播放测试
- SVGA-2.x-HamburgerArrow.svga：SVGA 2.x 兼容测试

SVG
- normal-svg.svg：普通内容和缩放复位
- thin-horizontal.svg：超宽横图
- thin-vertical.svg：超高竖图
- interaction-canvas.svg：在图片外空白区滚轮缩放、双击复位
- malformed.svg：损坏 SVG 的失败提示

Images
- animated-race-test.gif：快速打开、关闭和连续切换，检查 GIF 后台竞态
- animated-apng-test.png：APNG 动画、帧延时和循环测试
- malformed-apng.png：损坏 APNG 的静默失败与静态回退测试
- animated-webp-test.webp：动画 WebP 播放、帧延时和预览切换测试
- malformed-webp.webp：损坏 WebP 的错误提示与静态回退测试
- static-image.webp：普通静态 WebP 对照测试
- static-image.png：普通静态 PNG 对照测试
- malformed-jpeg.jpg：缺少结束标记的截断 JPEG 错误提示测试
- malformed-png.png：缺少 IEND 的截断 PNG 错误提示测试
- malformed-bmp.bmp：像素数据不完整的截断 BMP 错误提示测试
- malformed-tiff.tiff：IFD 数据不完整的截断 TIFF 错误提示测试
- malformed-avif.avif：ISO-BMFF 盒子长度超过文件的 AVIF 错误提示测试
- empty-image.png：零字节图片错误提示测试
- wrong-type.jpg：PNG 内容使用 JPEG 扩展名的类型不匹配测试
- static-image.tiff：普通静态 TIFF 对照测试

Cursor
- generated-cursor.cur：生成的有效 CUR 文件
- windows-aero-arrow.cur：Windows 自带 CUR
- windows-aero-busy.ani：Windows 自带动画 ANI

Video
- video-h264-aac.mp4：系统媒体控制中心和视频播放测试

Archives
- normal.zip：普通多目录 ZIP
- nested-archives.zip：选择 level-one/inner.zip 测试嵌套压缩包
- duplicate-paths.zip：包含重复路径，仍应显示其余文件
- unusual-paths.zip：Windows 非法字符、路径穿越和保留设备名
- deep-tree.zip：32 层目录展开和导航
- damaged.zip：非 ZIP 内容，检查损坏提示
- truncated.zip：截断 ZIP，检查不完整提示
- empty-file.zip：包含零字节文件，检查预览失败提示

Office
- valid-minimal.docx：最小可读 Word 文档
- chart.docx：Word 内嵌柱形图，检查共享图表渲染器的标题、坐标轴和数值
- missing-image.docx：内嵌图片缺失，但正文仍应显示
- missing-document.docx：缺少主文档部件，应显示明确错误
- damaged.docx、truncated.docx：损坏和截断的 Word 文档
- valid-minimal.xlsx：最小可读 Excel 工作簿
- formats.xlsx：合并单元格、公式、日期、布尔值、百分比、人民币、列宽行高、隐藏行列、自动换行、字体填充边框、网格线、冻结窗格、图片裁剪、带填充边框阴影和逐段字体样式的文本框、左侧图例与扇区炸开饼图、带次坐标轴和目标标签的堆积组合图、带趋势线和数值标签的散点图
- advanced-charts.xlsx：气泡大小、线性与移动平均趋势线、双数值轴、雷达图、甜甜圈孔径、起始角度、扇区炸开和图例位置
- missing-workbook.xlsx：缺少主工作簿部件，应显示统一错误页
- damaged.xlsx：损坏的 Excel 工作簿，检查统一的居中错误页
- truncated.xlsx：截断的 Excel 工作簿，检查统一错误页且失败结果不会进入缓存
- valid-minimal.pptx：最小可读 PowerPoint 文档
- missing-image.pptx：内嵌图片缺失，但幻灯片文字仍应显示
- smartart-data-fallback.pptx：没有预计算 SmartArt 绘图部件时，从 diagramData 显示可读节点卡片
- missing-presentation.pptx：缺少主演示文稿部件，应走原生兜底或显示错误
- damaged.pptx、truncated.pptx：损坏和截断的 PowerPoint 文档

建议：启动 Build\Release\QuickLook-Next.exe 后打开任务管理器，切换到“详细信息”，
按 QuickLook-Next 和 msedgewebview2 查看进程。图片和视频不加载 WebView2；
Markdown、HTML、SVG、SVGA 等网页型预览才可能启动 WebView2 子进程。
"@

Set-Content -Path (Join-Path $Destination 'README.txt') -Value $readme -Encoding utf8NoBOM

Get-ChildItem -Path $Destination -Recurse -File |
    Sort-Object FullName |
    Select-Object @{Name='Path';Expression={$_.FullName}},Length

#requires -Version 7.0
# Generates OCR test images from HTML/SVG, picks the smaller of PNG/JPEG, and writes them to TestData/Ocr.
# Requires Edge or Chrome. Run from anywhere: pwsh scripts/ocr-testdata/render.ps1

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing.Common

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$outputDirectory = Join-Path $repoRoot 'MemeManager.Core.Tests\TestData\Ocr'
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
Get-ChildItem $outputDirectory -File |
    Where-Object { $_.Extension -in '.png', '.jpg' } |
    Remove-Item -Force

$browser = @(
    'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
    'C:\Program Files\Microsoft\Edge\Application\msedge.exe',
    'C:\Program Files\Google\Chrome\Application\chrome.exe'
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $browser) {
    throw 'Edge or Chrome was not found.'
}

$tempDirectory = Join-Path $env:TEMP ("ocr-testdata-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tempDirectory | Out-Null
$profileDirectory = Join-Path $tempDirectory 'browser-profile'

function Convert-ToJpeg {
    param(
        [Parameter(Mandatory)] [string] $PngPath,
        [Parameter(Mandatory)] [string] $JpgPath,
        [int] $Quality = 92
    )

    $image = [System.Drawing.Image]::FromFile($PngPath)
    try {
        $codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() |
            Where-Object { $_.MimeType -eq 'image/jpeg' } |
            Select-Object -First 1
        $parameters = New-Object System.Drawing.Imaging.EncoderParameters(1)
        $parameters.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter(
            [System.Drawing.Imaging.Encoder]::Quality, [long]$Quality)
        try {
            $image.Save($JpgPath, $codec, $parameters)
        }
        finally {
            $parameters.Dispose()
        }
    }
    finally {
        $image.Dispose()
    }
}

$scenarios = @(
    @{
        Name   = 'en_hello_world'
        Width  = 480
        Height = 160
        Svg    = @'
<text x="240" y="80" font-family="Arial" font-size="64" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">hello world</text>
'@
    }
    @{
        Name   = 'zh_nihao_shijie'
        Width  = 480
        Height = 160
        Svg    = @'
<text x="240" y="80" font-family="Microsoft YaHei" font-size="64" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">你好世界</text>
'@
    }
    @{
        Name   = 'mixed_abc_zh_123'
        Width  = 480
        Height = 160
        Svg    = @'
<text x="240" y="80" font-family="Microsoft YaHei" font-size="56" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">ABC你好123</text>
'@
    }
    @{
        Name   = 'multiline_mixed'
        Width  = 480
        Height = 320
        Svg    = @'
<text x="240" y="70" font-family="Segoe UI" font-size="40" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">Meme Manager</text>
<text x="240" y="160" font-family="Microsoft YaHei" font-size="32" fill="#000000" text-anchor="middle" dominant-baseline="central">表情包 OCR 测试</text>
<text x="240" y="250" font-family="Consolas" font-size="28" fill="#000000" text-anchor="middle" dominant-baseline="central">line 3: 12345</text>
'@
    }
    @{
        Name   = 'ring_en'
        Width  = 480
        Height = 480
        Svg    = @'
<defs><path id="ring" d="M 240 70 A 130 130 0 1 1 239.9 70" fill="none"/></defs>
<text font-family="Segoe UI" font-size="22" font-weight="bold" fill="#000000"><textPath href="#ring" startOffset="0">HELLO WORLD - MEME OCR - RING LAYOUT -</textPath></text>
'@
    }
    @{
        Name   = 'u_shape_en'
        Width  = 480
        Height = 240
        Svg    = @'
<defs><path id="u" d="M 120 40 L 120 150 Q 120 200 170 200 L 310 200 Q 360 200 360 150 L 360 40" fill="none"/></defs>
<text font-family="Segoe UI" font-size="26" font-weight="bold" fill="#000000"><textPath href="#u" startOffset="0">HELLO WORLD U SHAPE</textPath></text>
'@
    }
    @{
        Name   = 'diagonal_15'
        Width  = 480
        Height = 240
        Svg    = @'
<g transform="rotate(15 240 120)"><text x="240" y="120" font-family="Segoe UI" font-size="48" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text></g>
'@
    }
    @{
        Name   = 'diagonal_30'
        Width  = 480
        Height = 240
        Svg    = @'
<g transform="rotate(30 240 120)"><text x="240" y="120" font-family="Segoe UI" font-size="44" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text></g>
'@
    }
    @{
        Name   = 'diagonal_45'
        Width  = 480
        Height = 240
        Svg    = @'
<g transform="rotate(45 240 120)"><text x="240" y="120" font-family="Segoe UI" font-size="40" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text></g>
'@
    }
    @{
        Name   = 'rotated_90'
        Width  = 160
        Height = 480
        Svg    = @'
<g transform="rotate(90 80 240)"><text x="80" y="240" font-family="Segoe UI" font-size="48" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO</text></g>
'@
    }
    @{
        Name   = 'rotated_180'
        Width  = 480
        Height = 160
        Svg    = @'
<g transform="rotate(180 240 80)"><text x="240" y="80" font-family="Segoe UI" font-size="56" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text></g>
'@
    }
    @{
        Name   = 'rotated_270'
        Width  = 160
        Height = 480
        Svg    = @'
<g transform="rotate(270 80 240)"><text x="80" y="240" font-family="Segoe UI" font-size="48" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO</text></g>
'@
    }
    @{
        Name   = 'light_on_dark'
        Width  = 480
        Height = 160
        Bg     = '#121212'
        Svg    = @'
<text x="240" y="80" font-family="Segoe UI" font-size="56" font-weight="bold" fill="#f5f5f5" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text>
'@
    }
    @{
        Name   = 'low_contrast'
        Width  = 480
        Height = 160
        Bg     = '#9a9a9a'
        Svg    = @'
<text x="240" y="80" font-family="Segoe UI" font-size="56" font-weight="bold" fill="#7a7a7a" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text>
'@
    }
    @{
        Name   = 'noisy'
        Width  = 480
        Height = 160
        Svg    = @'
<defs><filter id="noise" x="0" y="0" width="100%" height="100%"><feTurbulence type="fractalNoise" baseFrequency="0.9" numOctaves="2" seed="7" result="n"/><feColorMatrix in="n" type="saturate" values="0"/></filter></defs>
<text x="240" y="80" font-family="Segoe UI" font-size="56" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text>
<rect width="100%" height="100%" filter="url(#noise)" opacity="0.3"/>
'@
    }
    @{
        Name   = 'tiny_32x32'
        Width  = 32
        Height = 32
        Svg    = @'
<text x="16" y="16" font-family="Segoe UI" font-size="16" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HI</text>
'@
    }
    @{
        Name   = 'wide_strip'
        Width  = 1000
        Height = 80
        Svg    = @'
<text x="500" y="40" font-family="Segoe UI" font-size="28" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text>
'@
    }
    @{
        Name   = 'tall_strip'
        Width  = 80
        Height = 1000
        Svg    = @'
<g transform="rotate(90 40 500)"><text x="40" y="500" font-family="Segoe UI" font-size="28" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text></g>
'@
    }
    @{
        Name   = 'font_simsun_zh'
        Width  = 480
        Height = 160
        Svg    = @'
<text x="240" y="80" font-family="SimSun" font-size="56" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">你好世界</text>
'@
    }
    @{
        Name   = 'font_consolas_en'
        Width  = 480
        Height = 160
        Svg    = @'
<text x="240" y="80" font-family="Consolas" font-size="56" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">HELLO WORLD</text>
'@
    }
    @{
        Name   = 'font_kaiti_zh'
        Width  = 480
        Height = 160
        Svg    = @'
<text x="240" y="80" font-family="KaiTi" font-size="56" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">你好世界</text>
'@
    }
    @{
        Name   = 'mixed_font_sizes'
        Width  = 480
        Height = 240
        Svg    = @'
<text x="240" y="55" font-family="Arial" font-size="88" font-weight="bold" fill="#000000" text-anchor="middle" dominant-baseline="central">BIG</text>
<text x="240" y="140" font-family="Segoe UI" font-size="20" fill="#000000" text-anchor="middle" dominant-baseline="central">small text</text>
<text x="240" y="205" font-family="Microsoft YaHei" font-size="44" fill="#000000" text-anchor="middle" dominant-baseline="central">中文</text>
'@
    }
    @{
        Name   = 'blank_white'
        Width  = 480
        Height = 160
        Svg    = ''
    }
)

$totalBytes = 0

try {
    foreach ($scenario in $scenarios) {
        $width = $scenario.Width
        $height = $scenario.Height
        $background = if ($scenario.ContainsKey('Bg')) { $scenario.Bg } else { '#ffffff' }

        $svg = @"
<svg width="$width" height="$height" viewBox="0 0 $width $height" xmlns="http://www.w3.org/2000/svg">
<rect width="$width" height="$height" fill="$background"/>
$($scenario.Svg)
</svg>
"@

        $html = @"
<!doctype html>
<html>
<head>
<meta charset="utf-8">
<style>
html, body { margin: 0; padding: 0; width: ${width}px; height: ${height}px; overflow: hidden; background: $background; }
</style>
</head>
<body>
$svg
</body>
</html>
"@

        $htmlPath = Join-Path $tempDirectory ($scenario.Name + '.html')
        Set-Content -Path $htmlPath -Value $html -Encoding utf8

        $pngPath = Join-Path $tempDirectory ($scenario.Name + '.png')
        $jpgPath = Join-Path $tempDirectory ($scenario.Name + '.jpg')
        $uri = [System.Uri]::new($htmlPath).AbsoluteUri

        & $browser --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 `
            "--user-data-dir=$profileDirectory" --no-first-run --no-default-browser-check `
            "--window-size=$width,$height" "--screenshot=$pngPath" --virtual-time-budget=1000 $uri 2>$null |
            Out-Null

        if (-not (Test-Path $pngPath)) {
            throw "Screenshot failed: $($scenario.Name)"
        }

        Convert-ToJpeg -PngPath $pngPath -JpgPath $jpgPath

        $pngSize = (Get-Item $pngPath).Length
        $jpgSize = (Get-Item $jpgPath).Length
        if ($pngSize -le $jpgSize) {
            $fileName = $scenario.Name + '.png'
            $size = $pngSize
        }
        else {
            $fileName = $scenario.Name + '.jpg'
            $size = $jpgSize
        }

        Copy-Item (Join-Path $tempDirectory $fileName) (Join-Path $outputDirectory $fileName) -Force
        $totalBytes += $size
        Write-Host ("{0,-24} {1,4}x{2,-4} {3,7:N0} bytes  {4}" -f $scenario.Name, $width, $height, $size, $fileName)
    }
}
finally {
    Remove-Item $tempDirectory -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ("Total: {0:N1} KiB, {1} images" -f ($totalBytes / 1KB), $scenarios.Count)

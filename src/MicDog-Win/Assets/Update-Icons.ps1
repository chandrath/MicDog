# Single Source of Truth (SSOT) Icon Pipeline for MicDog
# Replaces all app, tray, installer, and Stream Deck icons from Assets\Icons\Source\
param()

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$iconsDir = Join-Path $PSScriptRoot "Icons"
$sourceDir = Join-Path $iconsDir "Source"
$statusDir = Join-Path $iconsDir "Status"
$sdImagesDir = Join-Path $PSScriptRoot "..\StreamDeck.Plugin\com.appsphinx.micdog.sdPlugin\images"

New-Item -ItemType Directory -Path $statusDir -Force | Out-Null
New-Item -ItemType Directory -Path $sdImagesDir -Force | Out-Null

function Resize-Png {
    param([string]$SrcPath, [string]$DestPath, [int]$Size)
    $src = [System.Drawing.Image]::FromFile($SrcPath)
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($src, 0, 0, $Size, $Size)
    $g.Dispose()
    $src.Dispose()
    $bmp.Save($DestPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

function ConvertTo-MultiSizeIco {
    param([string]$SrcPngPath, [string]$DestIcoPath)
    $sizes = @(256, 64, 48, 32, 16)
    $src = [System.Drawing.Image]::FromFile($SrcPngPath)
    $pngStreams = @()

    foreach ($s in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap($s, $s)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.DrawImage($src, 0, 0, $s, $s)
        $g.Dispose()

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        $pngStreams += ,$ms.ToArray()
        $ms.Dispose()
    }
    $src.Dispose()

    $fs = [System.IO.File]::Open($DestIcoPath, [System.IO.FileMode]::Create)
    $bw = New-Object System.IO.BinaryWriter($fs)
    # ICONDIR header
    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]$sizes.Count)

    $offset = 6 + (16 * $sizes.Count)
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $bytes = $pngStreams[$i]
        $dim = if ($s -ge 256) { [byte]0 } else { [byte]$s }
        $bw.Write($dim)
        $bw.Write($dim)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([uint16]1)
        $bw.Write([uint16]32)
        $bw.Write([uint32]$bytes.Length)
        $bw.Write([uint32]$offset)
        $offset += $bytes.Length
    }
    foreach ($bytes in $pngStreams) {
        $bw.Write($bytes)
    }
    $bw.Dispose()
    $fs.Dispose()
}

$readySrc = Join-Path $sourceDir "mic-ready.png"
$mutedSrc = Join-Path $sourceDir "mic-muted.png"
$unavailSrc = Join-Path $sourceDir "mic-unavailable.png"

if (!(Test-Path $readySrc) -or !(Test-Path $mutedSrc) -or !(Test-Path $unavailSrc)) {
    throw "Missing source PNGs in $sourceDir (expected mic-ready.png, mic-muted.png, mic-unavailable.png)."
}

# 1. Generate multi-size Windows .ico files (App, Shortcuts, Installer, System Tray)
ConvertTo-MultiSizeIco -SrcPngPath $readySrc -DestIcoPath (Join-Path $iconsDir "app.ico")
ConvertTo-MultiSizeIco -SrcPngPath $readySrc -DestIcoPath (Join-Path $iconsDir "tray_ready.ico")
ConvertTo-MultiSizeIco -SrcPngPath $mutedSrc -DestIcoPath (Join-Path $iconsDir "tray_muted.ico")
ConvertTo-MultiSizeIco -SrcPngPath $unavailSrc -DestIcoPath (Join-Path $iconsDir "tray_unavailable.ico")

# 2. Generate 144x144 SSOT PNGs for Stream Deck & UI
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $statusDir "status_ready.png") -Size 144
Resize-Png -SrcPath $mutedSrc -DestPath (Join-Path $statusDir "status_muted.png") -Size 144
Resize-Png -SrcPath $unavailSrc -DestPath (Join-Path $statusDir "status_nomic.png") -Size 144

# 3. Generate Stream Deck manifest icons from mic-ready.png
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $iconsDir "pluginIcon.png") -Size 256
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $iconsDir "actionIcon.png") -Size 40
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $sdImagesDir "pluginIcon.png") -Size 256
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $sdImagesDir "pluginIcon@2x.png") -Size 512
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $sdImagesDir "actionIcon.png") -Size 40
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $sdImagesDir "actionIcon@2x.png") -Size 80

Write-Host "[Update-Icons] Synchronized app.ico, tray_*.ico, status_*.png, and Stream Deck manifest icons from Source/." -ForegroundColor Green

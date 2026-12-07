# Single Source of Truth (SSOT) Icon Pipeline for MicDog
# Keeps app.ico, status_*.png, and Stream Deck icons from Assets\Icons\Source\
# Generates tightly-cropped, stepwise-downscaled Tray & Overlay icons from Assets\Icons\Source\Tray\
param()

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$iconsDir = Join-Path $PSScriptRoot "Icons"
$sourceDir = Join-Path $iconsDir "Source"
$traySourceDir = Join-Path $sourceDir "Tray"
$statusDir = Join-Path $iconsDir "Status"
$sdImagesDir = Join-Path $PSScriptRoot "..\StreamDeck.Plugin\com.appsphinx.micdog.sdPlugin\images"

New-Item -ItemType Directory -Path $statusDir -Force | Out-Null
New-Item -ItemType Directory -Path $sdImagesDir -Force | Out-Null

function Get-TrimmedBounds {
    param([System.Drawing.Bitmap]$Bmp)
    $minX = $Bmp.Width; $minY = $Bmp.Height; $maxX = 0; $maxY = 0
    for ($y = 0; $y -lt $Bmp.Height; $y++) {
        for ($x = 0; $x -lt $Bmp.Width; $x++) {
            if ($Bmp.GetPixel($x, $y).A -gt 12) {
                if ($x -lt $minX) { $minX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    if ($maxX -le $minX -or $maxY -le $minY) {
        return New-Object System.Drawing.Rectangle(0, 0, $Bmp.Width, $Bmp.Height)
    }
    $w = $maxX - $minX + 1; $h = $maxY - $minY + 1; $side = [Math]::Max($w, $h)
    $cx = $minX + ($w / 2.0); $cy = $minY + ($h / 2.0)
    $sqX = [Math]::Max(0, [int][Math]::Floor($cx - ($side / 2.0)))
    $sqY = [Math]::Max(0, [int][Math]::Floor($cy - ($side / 2.0)))
    $sqW = [Math]::Min($side, $Bmp.Width - $sqX); $sqH = [Math]::Min($side, $Bmp.Height - $sqY)
    return New-Object System.Drawing.Rectangle($sqX, $sqY, $sqW, $sqH)
}

function Resize-BitmapStepwise {
    param([System.Drawing.Bitmap]$SrcBmp, [System.Drawing.Rectangle]$Crop, [int]$TargetSize)
    $cur = New-Object System.Drawing.Bitmap($Crop.Width, $Crop.Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g0 = [System.Drawing.Graphics]::FromImage($cur)
    $g0.DrawImage($SrcBmp, (New-Object System.Drawing.Rectangle(0, 0, $Crop.Width, $Crop.Height)), $Crop, [System.Drawing.GraphicsUnit]::Pixel)
    $g0.Dispose()
    while (($cur.Width / 2) -ge $TargetSize -and $cur.Width -gt ($TargetSize * 1.5)) {
        $nextW = [Math]::Max($TargetSize, [int][Math]::Round($cur.Width / 2.0))
        $next = New-Object System.Drawing.Bitmap($nextW, $nextW, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($next)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.DrawImage($cur, 0, 0, $nextW, $nextW)
        $g.Dispose(); $cur.Dispose(); $cur = $next
    }
    if ($cur.Width -ne $TargetSize) {
        $fin = New-Object System.Drawing.Bitmap($TargetSize, $TargetSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($fin)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.DrawImage($cur, 0, 0, $TargetSize, $TargetSize)
        $g.Dispose(); $cur.Dispose(); $cur = $fin
    }
    return $cur
}

function Resize-Png {
    param([string]$SrcPath, [string]$DestPath, [int]$Size, [switch]$Trim)
    $src = New-Object System.Drawing.Bitmap($SrcPath)
    try {
        $crop = if ($Trim) { Get-TrimmedBounds $src } else { New-Object System.Drawing.Rectangle(0, 0, $src.Width, $src.Height) }
        $bmp = Resize-BitmapStepwise $src $crop $Size
        $bmp.Save($DestPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
    } finally { $src.Dispose() }
}

function ConvertTo-MultiSizeIco {
    param([string]$SrcPngPath, [string]$DestIcoPath, [int[]]$Sizes = @(16, 20, 24, 32, 48, 64, 256), [switch]$Trim)
    $src = New-Object System.Drawing.Bitmap($SrcPngPath)
    try {
        $crop = if ($Trim) { Get-TrimmedBounds $src } else { New-Object System.Drawing.Rectangle(0, 0, $src.Width, $src.Height) }
        $pngStreams = @()
        foreach ($s in $Sizes) {
            $bmp = Resize-BitmapStepwise $src $crop $s
            $ms = New-Object System.IO.MemoryStream
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            $bmp.Dispose()
            $pngStreams += ,$ms.ToArray()
            $ms.Dispose()
        }
        $fs = [System.IO.File]::Open($DestIcoPath, [System.IO.FileMode]::Create)
        $bw = New-Object System.IO.BinaryWriter($fs)
        $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$Sizes.Count)
        $offset = 6 + (16 * $Sizes.Count)
        for ($i = 0; $i -lt $Sizes.Count; $i++) {
            $s = $Sizes[$i]; $bytes = $pngStreams[$i]
            $dim = if ($s -ge 256) { [byte]0 } else { [byte]$s }
            $bw.Write($dim); $bw.Write($dim); $bw.Write([byte]0); $bw.Write([byte]0)
            $bw.Write([uint16]1); $bw.Write([uint16]32)
            $bw.Write([uint32]$bytes.Length); $bw.Write([uint32]$offset)
            $offset += $bytes.Length
        }
        foreach ($bytes in $pngStreams) { $bw.Write($bytes) }
        $bw.Dispose(); $fs.Dispose()
    } finally { $src.Dispose() }
}

$readySrc = Join-Path $sourceDir "mic-ready.png"
$mutedSrc = Join-Path $sourceDir "mic-muted.png"
$unavailSrc = Join-Path $sourceDir "mic-unavailable.png"

if (!(Test-Path $readySrc) -or !(Test-Path $mutedSrc) -or !(Test-Path $unavailSrc)) {
    throw "Missing source PNGs in $sourceDir (expected mic-ready.png, mic-muted.png, mic-unavailable.png)."
}

# 1. App/Installer & Stream Deck Branding (preserved from Source/)
ConvertTo-MultiSizeIco -SrcPngPath $readySrc -DestIcoPath (Join-Path $iconsDir "app.ico") -Sizes @(256, 64, 48, 32, 16)
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $statusDir "status_ready.png") -Size 144
Resize-Png -SrcPath $mutedSrc -DestPath (Join-Path $statusDir "status_muted.png") -Size 144
Resize-Png -SrcPath $unavailSrc -DestPath (Join-Path $statusDir "status_nomic.png") -Size 144
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $iconsDir "pluginIcon.png") -Size 256
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $iconsDir "actionIcon.png") -Size 40
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $sdImagesDir "pluginIcon.png") -Size 256
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $sdImagesDir "pluginIcon@2x.png") -Size 512
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $sdImagesDir "actionIcon.png") -Size 40
Resize-Png -SrcPath $readySrc -DestPath (Join-Path $sdImagesDir "actionIcon@2x.png") -Size 80

# 2. System Tray & HUD Classic/DogMode Icons (from Source\Tray\ if present, else fallback to Source\)
$tReady = Join-Path $traySourceDir "tray-ready.png"
$tMuted = Join-Path $traySourceDir "tray-muted.png"
$tUnavail = Join-Path $traySourceDir "tray-unavailable.png"
$tDog = Join-Path $traySourceDir "tray-dogmode.png"

ConvertTo-MultiSizeIco -SrcPngPath $(if (Test-Path $tReady) { $tReady } else { $readySrc }) -DestIcoPath (Join-Path $iconsDir "tray_ready.ico") -Trim
ConvertTo-MultiSizeIco -SrcPngPath $(if (Test-Path $tMuted) { $tMuted } else { $mutedSrc }) -DestIcoPath (Join-Path $iconsDir "tray_muted.ico") -Trim
ConvertTo-MultiSizeIco -SrcPngPath $(if (Test-Path $tUnavail) { $tUnavail } else { $unavailSrc }) -DestIcoPath (Join-Path $iconsDir "tray_unavailable.ico") -Trim
if (Test-Path $tDog) {
    ConvertTo-MultiSizeIco -SrcPngPath $tDog -DestIcoPath (Join-Path $iconsDir "tray_dogmode.ico") -Trim
    Resize-Png -SrcPath $tDog -DestPath (Join-Path $statusDir "status_dogmode.png") -Size 128 -Trim
}
if (Test-Path $tReady) { Resize-Png -SrcPath $tReady -DestPath (Join-Path $statusDir "status_classic_ready.png") -Size 128 -Trim }
if (Test-Path $tMuted) { Resize-Png -SrcPath $tMuted -DestPath (Join-Path $statusDir "status_classic_muted.png") -Size 128 -Trim }
if (Test-Path $tUnavail) { Resize-Png -SrcPath $tUnavail -DestPath (Join-Path $statusDir "status_classic_nomic.png") -Size 128 -Trim }

Write-Host "[Update-Icons] Synchronized app.ico (Source/) and tray/HUD icons (Source/Tray/)." -ForegroundColor Green

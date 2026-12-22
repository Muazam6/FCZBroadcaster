# Builds every app icon from the FriendChatZone badge (Resources\logo.png):
#   - Resources\Icons\app.ico (16..256, used by the EXE, installer, shortcuts, tray)
#   - store-packaging\Images\* (MSIX tiles) and store-packaging\store-listing\* (Partner Center)
# Large sizes show the full FCZ / FRIENDCHATZONE badge; tiny sizes show only the FCZ letters so they stay legible.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$projectDir = Split-Path $PSScriptRoot -Parent
$badgePath  = Join-Path $projectDir "Resources\logo.png"
$icoPath    = Join-Path $projectDir "Resources\Icons\app.ico"
$outDir     = Join-Path $PSScriptRoot "Images"
$listingDir = Join-Path $PSScriptRoot "store-listing"
New-Item -ItemType Directory -Force -Path $outDir, $listingDir | Out-Null

$brandTeal = [System.Drawing.Color]::FromArgb(255, 7, 97, 126)     # #07617E (site header)
$tileTop   = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
$tileBot   = [System.Drawing.Color]::FromArgb(255, 226, 245, 252)  # soft FCZ cyan wash
$tileEdge  = [System.Drawing.Color]::FromArgb(70, 3, 173, 216)     # #03ADD8

$badge = [System.Drawing.Bitmap]::FromFile($badgePath)
$fullBadgeRect = [System.Drawing.Rectangle]::new(74, 220, 877, 545)   # frame + bubbles + FRIENDCHATZONE
$lettersRect   = [System.Drawing.Rectangle]::new(288, 276, 536, 290)  # FCZ letters only

function New-Canvas([int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)
    return @($bmp, $g)
}

function Get-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Fill-Tile($g, [single]$w, [single]$h, [bool]$rounded) {
    $rect = [System.Drawing.RectangleF]::new(0, 0, $w, $h)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $tileTop, $tileBot, 90
    if ($rounded) {
        $inset = [Math]::Max(0.5, $w * 0.01)
        $path = Get-RoundedPath $inset $inset ($w - 2 * $inset) ($h - 2 * $inset) ($w * 0.2)
        $g.FillPath($brush, $path)
        $pen = New-Object System.Drawing.Pen $tileEdge, ([single][Math]::Max(1, $w / 96))
        $g.DrawPath($pen, $path)
        $pen.Dispose(); $path.Dispose()
    } else {
        $g.FillRectangle($brush, $rect)
    }
    $brush.Dispose()
}

function Draw-Fit($g, [System.Drawing.Rectangle]$srcRect, [single]$cx, [single]$cy, [single]$maxW, [single]$maxH) {
    $scale = [Math]::Min($maxW / $srcRect.Width, $maxH / $srcRect.Height)
    $w = $srcRect.Width * $scale; $h = $srcRect.Height * $scale
    $dest = [System.Drawing.RectangleF]::new($cx - $w / 2, $cy - $h / 2, $w, $h)
    $g.DrawImage($badge, $dest, [System.Drawing.RectangleF]$srcRect, [System.Drawing.GraphicsUnit]::Pixel)
}

# App-icon style: rounded tile. Small sizes render directly at target size (sharper than downscaling).
function New-IconImage([int]$size) {
    $bmp, $g = New-Canvas $size $size
    Fill-Tile $g $size $size $true
    if ($size -le 44) {
        Draw-Fit $g $lettersRect ($size / 2) ($size / 2) ($size * 0.9) ($size * 0.8)
    } else {
        Draw-Fit $g $fullBadgeRect ($size / 2) ($size / 2) ($size * 0.84) ($size * 0.84)
    }
    $g.Dispose()
    return $bmp
}

# Square Start tile: full-bleed (Windows rounds/crops tiles itself).
function New-SquareTile([int]$size) {
    $bmp, $g = New-Canvas $size $size
    Fill-Tile $g $size $size $false
    Draw-Fit $g $fullBadgeRect ($size / 2) ($size / 2) ($size * 0.82) ($size * 0.82)
    $g.Dispose()
    return $bmp
}

function New-WideTile([int]$w, [int]$h) {
    $bmp, $g = New-Canvas $w $h
    Fill-Tile $g $w $h $false
    Draw-Fit $g $fullBadgeRect ($w * 0.29) ($h / 2) ($w * 0.5) ($h * 0.74)
    $font = New-Object System.Drawing.Font "Segoe UI Semibold", ([single]($h * 0.135)), ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $brush = New-Object System.Drawing.SolidBrush $brandTeal
    $text = "Broadcaster"
    $size = $g.MeasureString($text, $font)
    $tx = $w * 0.775 - $size.Width / 2
    $ty = ($h - $size.Height) / 2
    $g.DrawString($text, $font, $brush, [single]$tx, [single]$ty)
    $font.Dispose(); $brush.Dispose(); $g.Dispose()
    return $bmp
}

function Save-Png([System.Drawing.Bitmap]$bmp, [string]$path) {
    if (Test-Path $path) { Remove-Item $path -Force }
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "Created $(Split-Path $path -Leaf) ($($bmp.Width) x $($bmp.Height))" -ForegroundColor Green
}

function Get-PngBytes([System.Drawing.Bitmap]$bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray(); $ms.Dispose()
    return ,$bytes
}

# 32-bit DIB icon entry (classic format; best compatibility for sizes below 256).
function Get-DibBytes([System.Drawing.Bitmap]$bmp) {
    $w = $bmp.Width; $h = $bmp.Height
    $data = $bmp.LockBits([System.Drawing.Rectangle]::new(0, 0, $w, $h),
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $pixels = New-Object byte[] ($stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $maskStride = [int]([Math]::Ceiling($w / 32.0) * 4)
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int]40); $bw.Write([int]$w); $bw.Write([int]($h * 2))
    $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]0)
    $bw.Write([int]($w * $h * 4 + $maskStride * $h))
    $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    for ($y = $h - 1; $y -ge 0; $y--) { $bw.Write($pixels, $y * $stride, $w * 4) }
    $mask = New-Object byte[] ($maskStride * $h)
    $bw.Write($mask)
    $bw.Flush()
    $bytes = $ms.ToArray(); $bw.Dispose(); $ms.Dispose()
    return ,$bytes
}

function Save-Ico([int[]]$sizes, [string]$path) {
    $entries = @()
    foreach ($s in $sizes) {
        $img = New-IconImage $s
        $bytes = if ($s -ge 256) { Get-PngBytes $img } else { Get-DibBytes $img }
        $entries += ,@($s, $bytes)
        $img.Dispose()
    }
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$entries.Count)
    $offset = 6 + 16 * $entries.Count
    foreach ($e in $entries) {
        $dim = if ($e[0] -ge 256) { 0 } else { $e[0] }
        $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([int16]1); $bw.Write([int16]32)
        $bw.Write([int]$e[1].Length); $bw.Write([int]$offset)
        $offset += $e[1].Length
    }
    foreach ($e in $entries) { $bw.Write($e[1]) }
    $bw.Flush()
    [System.IO.File]::WriteAllBytes($path, $ms.ToArray())
    $bw.Dispose(); $ms.Dispose()
    Write-Host "Created $(Split-Path $path -Leaf) ($($sizes -join ', '))" -ForegroundColor Green
}

Write-Host "Building FCZ brand icons from $badgePath" -ForegroundColor Cyan

Save-Ico @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256) $icoPath

# Tightly cropped badge for in-app use (header, dialogs) so it renders large and sharp
$crop, $cg = New-Canvas $fullBadgeRect.Width $fullBadgeRect.Height
$cg.DrawImage($badge, [System.Drawing.Rectangle]::new(0, 0, $fullBadgeRect.Width, $fullBadgeRect.Height), $fullBadgeRect, [System.Drawing.GraphicsUnit]::Pixel)
$cg.Dispose()
Save-Png $crop (Join-Path $projectDir "Resources\logo_badge.png")
$crop.Dispose()

$master = New-IconImage 1024
Save-Png $master (Join-Path $outDir "TileMaster_1024.png")
$master.Dispose()

foreach ($spec in @(
    @("StoreLogo.png", 50), @("StoreLogo.scale-200.png", 100),
    @("Square44x44Logo.png", 44), @("Square44x44Logo.scale-200.png", 88))) {
    $img = New-IconImage $spec[1]; Save-Png $img (Join-Path $outDir $spec[0]); $img.Dispose()
}

foreach ($spec in @(@("Square150x150Logo.png", 150), @("Square150x150Logo.scale-200.png", 300))) {
    $img = New-SquareTile $spec[1]; Save-Png $img (Join-Path $outDir $spec[0]); $img.Dispose()
}

foreach ($spec in @(@("Wide310x150Logo.png", 310, 150), @("Wide310x150Logo.scale-200.png", 620, 300))) {
    $img = New-WideTile $spec[1] $spec[2]; Save-Png $img (Join-Path $outDir $spec[0]); $img.Dispose()
}

foreach ($spec in @(@("StoreTile_300x300.png", 300), @("StoreTile_150x150.png", 150), @("StoreTile_71x71.png", 71))) {
    $img = New-SquareTile $spec[1]; Save-Png $img (Join-Path $listingDir $spec[0]); $img.Dispose()
}
$box = New-SquareTile 1080; Save-Png $box (Join-Path $listingDir "BoxArt_1080x1080.png"); $box.Dispose()

$badge.Dispose()
Write-Host "Done." -ForegroundColor Cyan

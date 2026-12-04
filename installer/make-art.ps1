# Draws the pictures shown in the .msi installer's windows (dialog.bmp and banner.bmp).
# Only needed if you want to change them:   .\installer\make-art.ps1

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$here = $PSScriptRoot

# The app icon's largest picture. It's stored as a PNG inside the .ico, which System.Drawing.Icon can't decode, so read it directly.
$ico = [System.IO.File]::ReadAllBytes((Join-Path $here '..\ScreenSaverSettings\Assets\app.ico'))
$best = $null
for ($i = 0; $i -lt [BitConverter]::ToUInt16($ico, 4); $i++) {
    $entry = 6 + 16 * $i
    $size = if ($ico[$entry] -eq 0) { 256 } else { $ico[$entry] }
    if ($null -eq $best -or $size -gt $best.Size) {
        $best = @{ Size = $size; Length = [BitConverter]::ToInt32($ico, $entry + 8); Offset = [BitConverter]::ToInt32($ico, $entry + 12) }
    }
}
$appImage = [System.Drawing.Image]::FromStream((New-Object System.IO.MemoryStream($ico, $best.Offset, $best.Length)))

function Add-RoundedRect($g, $brush, [float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $r * 2, $r * 2, 180, 90)
    $path.AddArc($x + $w - $r * 2, $y, $r * 2, $r * 2, 270, 90)
    $path.AddArc($x + $w - $r * 2, $y + $h - $r * 2, $r * 2, $r * 2, 0, 90)
    $path.AddArc($x, $y + $h - $r * 2, $r * 2, $r * 2, 90, 90)
    $path.CloseFigure()
    $g.FillPath($brush, $path)
    $path.Dispose()
}

function Add-Glow($g, [float]$x, [float]$y, [float]$size, [System.Drawing.Color]$color) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddEllipse($x - $size / 2, $y - $size / 2, $size, $size)
    $brush = New-Object System.Drawing.Drawing2D.PathGradientBrush($path)
    $brush.CenterColor = $color
    $brush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, $color))
    $g.FillPath($brush, $path)
    $brush.Dispose(); $path.Dispose()
}

function Add-Aurora($g, [System.Drawing.Rectangle]$area) {
    $base = New-Object System.Drawing.Drawing2D.LinearGradientBrush($area,
        [System.Drawing.Color]::FromArgb(255, 11, 14, 38), [System.Drawing.Color]::FromArgb(255, 26, 22, 70), 70)
    $g.FillRectangle($base, $area)
    $base.Dispose()
    $g.SetClip($area)
    $w = $area.Width; $h = $area.Height; $x = $area.X; $y = $area.Y
    Add-Glow $g ($x + $w * 0.15) ($y + $h * 0.2) ($h * 1.1) ([System.Drawing.Color]::FromArgb(190, 64, 120, 255))
    Add-Glow $g ($x + $w * 0.9) ($y + $h * 0.45) ($h * 0.95) ([System.Drawing.Color]::FromArgb(170, 236, 72, 170))
    Add-Glow $g ($x + $w * 0.3) ($y + $h * 0.95) ($h * 1.0) ([System.Drawing.Color]::FromArgb(170, 120, 80, 255))
    Add-Glow $g ($x + $w * 0.75) ($y + $h * 0.05) ($h * 0.6) ([System.Drawing.Color]::FromArgb(140, 40, 200, 230))
    $g.ResetClip()
}

function New-Canvas([int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::White)
    return $bmp, $g
}

# Welcome and finish pages: 493 x 312, art on the left (the page's own text starts at about x = 180).
$bmp, $g = New-Canvas 493 312
$panel = New-Object System.Drawing.Rectangle(0, 0, 164, 312)
Add-Aurora $g $panel
$tile = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(235, 255, 255, 255))
Add-RoundedRect $g $tile 34 58 96 96 22
$g.DrawImage($appImage, 44, 68, 76, 76)
$center = New-Object System.Drawing.StringFormat
$center.Alignment = 'Center'
$title = New-Object System.Drawing.Font('Segoe UI Semibold', 13, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$small = New-Object System.Drawing.Font('Segoe UI', 11, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$g.DrawString('Screen Saver Settings', $title, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF(8, 164, 148, 40)), $center)
$faint = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(170, 255, 255, 255))
$g.DrawString("Made with $([char]0x2665) by Brayden", $small, $faint, (New-Object System.Drawing.RectangleF(8, 280, 148, 20)), $center)
$g.Dispose()
$bmp.Save((Join-Path $here 'dialog.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp)
$bmp.Dispose()

# Top banner on the other pages: 493 x 58, art on the right (the page's title sits on the left).
$bmp, $g = New-Canvas 493 58
$g.DrawImage($appImage, 437, 7, 44, 44)
$g.Dispose()
$bmp.Save((Join-Path $here 'banner.bmp'), [System.Drawing.Imaging.ImageFormat]::Bmp)
$bmp.Dispose()

"Made dialog.bmp and banner.bmp"

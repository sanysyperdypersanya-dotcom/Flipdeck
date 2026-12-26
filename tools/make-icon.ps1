param([string]$OutDir = (Join-Path $PSScriptRoot '..\src\FlipDock.App\Assets'))

Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$size = 32
$bmp = New-Object System.Drawing.Bitmap($size, $size)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

$bg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 32, 120, 214))
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$r = 7
$path.AddArc(0, 0, $r * 2, $r * 2, 180, 90)
$path.AddArc($size - $r * 2, 0, $r * 2, $r * 2, 270, 90)
$path.AddArc($size - $r * 2, $size - $r * 2, $r * 2, $r * 2, 0, 90)
$path.AddArc(0, $size - $r * 2, $r * 2, $r * 2, 90, 90)
$path.CloseFigure()
$g.FillPath($bg, $path)

$white = [System.Drawing.Brushes]::White
# top panel bar and bottom panel bar with small arrows hinting at a flip
$g.FillRectangle($white, 6, 8, 20, 5)
$g.FillRectangle($white, 6, 19, 20, 5)
$arrow = [System.Drawing.Point[]]@(
    (New-Object System.Drawing.Point(16, 14)),
    (New-Object System.Drawing.Point(12, 17)),
    (New-Object System.Drawing.Point(20, 17))
)
$g.FillPolygon($white, $arrow)

$g.Dispose()
$bmp.Save((Join-Path $OutDir 'FlipDock.png'), [System.Drawing.Imaging.ImageFormat]::Png)

$hicon = $bmp.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($hicon)
$fs = [System.IO.File]::Create((Join-Path $OutDir 'FlipDock.ico'))
$icon.Save($fs)
$fs.Close()
$icon.Dispose()
$bmp.Dispose()
Write-Host "Icon written to $OutDir"

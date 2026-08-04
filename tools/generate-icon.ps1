# One-off icon generator: draws a simple dark rounded-square with a Steam-blue "S" glyph,
# renders at 256x256 PNG, then hand-packs a minimal single-frame PNG-in-ICO container.
# Not part of the shipped app - run once (or whenever the icon needs regenerating).

param(
    [string[]]$OutputPaths = @(
        (Join-Path $repoRoot "SteamToolkit\Assets\app.ico"),
        (Join-Path $repoRoot "SteamToolkitInstaller\Assets\app.ico")
    )
)

Add-Type -AssemblyName System.Drawing

$size = 256
$bmp = New-Object System.Drawing.Bitmap $size, $size
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
$g.Clear([System.Drawing.Color]::Transparent)

# Rounded dark-navy square background
$bgColor = [System.Drawing.Color]::FromArgb(255, 0x1B, 0x28, 0x38)
$bgBrush = New-Object System.Drawing.SolidBrush $bgColor
$radius = 48
$rect = New-Object System.Drawing.Rectangle 0, 0, $size, $size

function New-RoundedRectPath([System.Drawing.Rectangle]$r, [int]$rad) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $rad * 2
    $path.AddArc($r.X, $r.Y, $d, $d, 180, 90)
    $path.AddArc($r.Right - $d, $r.Y, $d, $d, 270, 90)
    $path.AddArc($r.Right - $d, $r.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($r.X, $r.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

$path = New-RoundedRectPath -r $rect -rad $radius
$g.FillPath($bgBrush, $path)

# Border accent ring
$accentColor = [System.Drawing.Color]::FromArgb(255, 0x66, 0xC0, 0xF4)
$pen = New-Object System.Drawing.Pen $accentColor, 6
$innerRect = New-Object System.Drawing.Rectangle 4, 4, ($size - 8), ($size - 8)
$innerPath = New-RoundedRectPath -r $innerRect -rad ($radius - 4)
$g.DrawPath($pen, $innerPath)

# Bold "S" glyph, centered
$fontFamily = New-Object System.Drawing.FontFamily "Segoe UI"
$fontStyleBold = [System.Drawing.FontStyle]::Bold
$graphicsUnitPixel = [System.Drawing.GraphicsUnit]::Pixel
$font = New-Object System.Drawing.Font($fontFamily, 150, $fontStyleBold, $graphicsUnitPixel)
$textBrush = New-Object System.Drawing.SolidBrush $accentColor
$text = "S"
$textSize = $g.MeasureString($text, $font)
$x = ($size - $textSize.Width) / 2
$y = ($size - $textSize.Height) / 2 - 6
$g.DrawString($text, $font, $textBrush, [float]$x, [float]$y)

$g.Dispose()

# Save as PNG into a memory stream
$ms = New-Object System.IO.MemoryStream
$bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $ms.ToArray()
$ms.Dispose()
$bmp.Dispose()

foreach ($outPath in $OutputPaths) {
    $dir = Split-Path $outPath -Parent
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }

    # Minimal ICO container wrapping a single 256x256 PNG-compressed frame.
    $fs = [System.IO.File]::Open($outPath, [System.IO.FileMode]::Create)
    $bw = New-Object System.IO.BinaryWriter $fs

    # ICONDIR: reserved(2)=0, type(2)=1 (icon), count(2)=1
    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]1)

    # ICONDIRENTRY: width(1)=0(=256), height(1)=0(=256), colorcount(1)=0, reserved(1)=0,
    # planes(2)=1, bitcount(2)=32, bytesInRes(4), imageOffset(4)
    $bw.Write([byte]0)   # width 0 => 256
    $bw.Write([byte]0)   # height 0 => 256
    $bw.Write([byte]0)   # color count
    $bw.Write([byte]0)   # reserved
    $bw.Write([UInt16]1) # planes
    $bw.Write([UInt16]32) # bitcount
    $bw.Write([UInt32]$pngBytes.Length) # bytes in resource
    $bw.Write([UInt32]22) # offset (6 header + 16 entry = 22)

    $bw.Write($pngBytes)
    $bw.Flush()
    $bw.Close()
    $fs.Close()

    Write-Host "Wrote icon: $outPath ($($pngBytes.Length) bytes payload)"
}

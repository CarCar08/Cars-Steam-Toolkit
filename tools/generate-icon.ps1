<#
    Generates the application icon for Car's Steam Toolkit.

    V1 shipped a single 256x256 frame, so Windows downscaled it for the tray, Alt-Tab and the
    Start Menu, which looks soft at small sizes. This emits a proper multi-resolution .ico with
    every size Windows asks for, and simplifies the artwork below 32px where fine detail turns
    to mush.

    Run from anywhere:  pwsh -File tools\generate-icon.ps1
#>

[CmdletBinding()]
param(
    [string[]]$OutputPaths = @(),
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path -Parent $PSScriptRoot
if ($OutputPaths.Count -eq 0) {
    $OutputPaths = @(Join-Path $repoRoot "SteamToolkit\Assets\app.ico")
}

# Palette matches Palette.Dark.xaml so the icon belongs to the same design system.
$navy      = [System.Drawing.Color]::FromArgb(255, 0x14, 0x1D, 0x28)
$navyEdge  = [System.Drawing.Color]::FromArgb(255, 0x22, 0x30, 0x3F)
$steamBlue = [System.Drawing.Color]::FromArgb(255, 0x66, 0xC0, 0xF4)

$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)

function New-IconBitmap([int]$size) {
    $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)

    $g.SmoothingMode     = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)

    $radius = [Math]::Max(2, [int]($size * 0.22))
    $inset  = [Math]::Max(0, [int]($size * 0.02))
    $rect   = New-Object System.Drawing.Rectangle($inset, $inset, ($size - 2 * $inset - 1), ($size - 2 * $inset - 1))

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc(($rect.Right - $d), $rect.Y, $d, $d, 270, 90)
    $path.AddArc(($rect.Right - $d), ($rect.Bottom - $d), $d, $d, 0, 90)
    $path.AddArc($rect.X, ($rect.Bottom - $d), $d, $d, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $navyEdge, $navy, 90)
    $g.FillPath($brush, $path)
    $brush.Dispose()

    $fmt = New-Object System.Drawing.StringFormat
    $fmt.Alignment = [System.Drawing.StringAlignment]::Center
    $fmt.LineAlignment = [System.Drawing.StringAlignment]::Center
    $textBrush = New-Object System.Drawing.SolidBrush($steamBlue)
    $layout = New-Object System.Drawing.RectangleF(0, 0, $size, $size)

    if ($size -ge 32) {
        # Ring plus wordmark, where both still read clearly.
        $ringWidth = [Math]::Max(1.0, $size * 0.055)
        $ringInset = $size * 0.16
        $pen = New-Object System.Drawing.Pen($steamBlue, $ringWidth)
        $g.DrawEllipse($pen, $ringInset, $ringInset, ($size - 2 * $ringInset), ($size - 2 * $ringInset))
        $pen.Dispose()

        $font = New-Object System.Drawing.Font("Segoe UI", ($size * 0.40), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    }
    else {
        # Below 32px a ring and a glyph collide into noise, so draw only the letterform.
        $font = New-Object System.Drawing.Font("Segoe UI", ($size * 0.68), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    }

    $g.DrawString("S", $font, $textBrush, $layout, $fmt)

    $font.Dispose(); $textBrush.Dispose(); $fmt.Dispose(); $path.Dispose(); $g.Dispose()
    return $bitmap
}

# Render every size to an in-memory PNG.
$frames = @()
foreach ($size in $sizes) {
    $bitmap = New-IconBitmap $size
    $stream = New-Object System.IO.MemoryStream
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames += [pscustomobject]@{ Size = $size; Bytes = $stream.ToArray() }
    $stream.Dispose()
    $bitmap.Dispose()
}

# Pack into an ICO container. Each frame is stored as PNG, which Windows Vista and later read
# natively and which keeps the 256x256 frame small.
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)

$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$frames.Count)

$offset = 6 + (16 * $frames.Count)
foreach ($frame in $frames) {
    # 0 means 256 in the ICO directory.
    $dim = if ($frame.Size -ge 256) { 0 } else { $frame.Size }

    $bw.Write([Byte]$dim)
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$frame.Bytes.Length)
    $bw.Write([UInt32]$offset)

    $offset += $frame.Bytes.Length
}

foreach ($frame in $frames) { $bw.Write($frame.Bytes) }

$bw.Flush()
$iconBytes = $ms.ToArray()
$bw.Dispose(); $ms.Dispose()

foreach ($path in $OutputPaths) {
    $dir = Split-Path -Parent $path
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }

    [System.IO.File]::WriteAllBytes($path, $iconBytes)
    if (-not $Quiet) {
        Write-Host ("Wrote {0} ({1:N0} bytes, {2} sizes)" -f $path, $iconBytes.Length, $frames.Count)
    }
}

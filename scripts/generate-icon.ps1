# Generates assets\icon.ico (multi-size Windows 11 Fluent Yamaha tuning forks icon)
# and a visual preview sheet in %TEMP%\yamaha_logo_check.png.
param(
    [switch]$Preview
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$assetsDir = Join-Path $root 'assets'
if (-not (Test-Path $assetsDir)) { New-Item -ItemType Directory -Path $assetsDir | Out-Null }

function Draw-YamahaForks {
    param(
        [System.Drawing.Graphics]$g,
        [float]$cx,
        [float]$cy,
        [float]$radius,
        [System.Drawing.Color]$color,
        [bool]$compactTray = $false
    )

    [float]$ringW = if ($compactTray) { [Math]::Max(1.25, ($radius * 0.145)) } else { [Math]::Max(1.3, ($radius * 0.125)) }
    $ringPen = New-Object System.Drawing.Pen($color, $ringW)
    $ringPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawEllipse($ringPen, [float]($cx - $radius), [float]($cy - $radius), [float]($radius * 2.0), [float]($radius * 2.0))
    $ringPen.Dispose()

    [float]$tineW = if ($compactTray) { [Math]::Max(1.05, ($radius * 0.105)) } else { [Math]::Max(1.15, ($radius * 0.088)) }
    $forkPen = New-Object System.Drawing.Pen($color, $tineW)
    $forkPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $forkPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $forkPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    # Classic Yamaha 3 crossed tuning forks:
    # Twin parallel prongs reach toward outer ring (12, 4, 8 o'clock);
    # Curved yoke meets stem cleanly above center; single stem passes through center to 6, 10, 2 o'clock.
    [float]$halfGap = if ($compactTray) { $radius * 0.14 } else { $radius * 0.125 }
    [float]$prongTipY = -$radius * 0.87
    [float]$yokeTopY = -$radius * 0.36
    [float]$yokeBottomY = -$radius * 0.19
    [float]$stemEndY = $radius * 0.78

    foreach ($angle in @(0.0, 120.0, 240.0)) {
        $state = $g.Save()
        $g.TranslateTransform($cx, $cy)
        $g.RotateTransform([float]$angle)

        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddLine([float](-$halfGap), $prongTipY, [float](-$halfGap), $yokeTopY)
        $path.AddBezier(
            [float](-$halfGap), $yokeTopY,
            [float](-$halfGap), $yokeBottomY,
            [float]$halfGap, $yokeBottomY,
            [float]$halfGap, $yokeTopY
        )
        $path.AddLine([float]$halfGap, $yokeTopY, [float]$halfGap, $prongTipY)
        $g.DrawPath($forkPen, $path)
        $path.Dispose()

        $g.DrawLine($forkPen, [float]0.0, [float]($yokeBottomY + ($radius * 0.02)), [float]0.0, $stemEndY)

        $g.Restore($state)
    }

    # Crisp tiny hub fill at center so the 3 intersecting stems merge seamlessly
    [float]$hubR = $tineW * 0.65
    $hubBrush = New-Object System.Drawing.SolidBrush($color)
    $g.FillEllipse($hubBrush, [float]($cx - $hubR), [float]($cy - $hubR), [float]($hubR * 2.0), [float]($hubR * 2.0))
    $hubBrush.Dispose()

    $forkPen.Dispose()
}

function Create-FluentTileBitmap {
    param([int]$size)

    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    [float]$pad = [Math]::Max(1.0, ($size * 0.055))
    [float]$w = $size - ($pad * 2.0)
    $rect = New-Object System.Drawing.RectangleF($pad, $pad, $w, $w)
    [float]$corner = $rect.Width * 0.24
    [float]$d = $corner * 2.0

    $tilePath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tilePath.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $tilePath.AddArc([float]($rect.Right - $d), $rect.Y, $d, $d, 270, 90)
    $tilePath.AddArc([float]($rect.Right - $d), [float]($rect.Bottom - $d), $d, $d, 0, 90)
    $tilePath.AddArc($rect.X, [float]($rect.Bottom - $d), $d, $d, 90, 90)
    $tilePath.CloseFigure()

    # Smooth Windows 11 Fluent diagonal gradient (no harsh glass split)
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF($rect.X, $rect.Y)),
        (New-Object System.Drawing.PointF($rect.Right, $rect.Bottom)),
        [System.Drawing.Color]::FromArgb(255, 62, 166, 255),
        [System.Drawing.Color]::FromArgb(255, 0, 90, 178)
    )
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend(3)
    $blend.Colors = @(
        [System.Drawing.Color]::FromArgb(255, 76, 194, 255),
        [System.Drawing.Color]::FromArgb(255, 0, 120, 212),
        [System.Drawing.Color]::FromArgb(255, 11, 74, 158)
    )
    $blend.Positions = @([float]0.0, [float]0.48, [float]1.0)
    $bgBrush.InterpolationColors = $blend
    $g.FillPath($bgBrush, $tilePath)
    $bgBrush.Dispose()

    # Subtle ambient radial highlight in upper-left (modern WinUI 3 Fluent lighting)
    if ($size -ge 32) {
        $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        $glowPath.AddEllipse([float]($rect.X - ($w * 0.25)), [float]($rect.Y - ($w * 0.35)), [float]($w * 1.15), [float]($w * 1.15))
        $glowBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($glowPath)
        $glowBrush.CenterColor = [System.Drawing.Color]::FromArgb(46, 255, 255, 255)
        $glowBrush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 255, 255, 255))
        $g.SetClip($tilePath)
        $g.FillPath($glowBrush, $glowPath)
        $g.ResetClip()
        $glowBrush.Dispose()
        $glowPath.Dispose()
    }

    # Subtle Fluent 1px top-lit hairline border
    [float]$bwPen = [Math]::Max(1.0, ($size * 0.015))
    $borderBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF($rect.X, $rect.Y)),
        (New-Object System.Drawing.PointF($rect.X, $rect.Bottom)),
        [System.Drawing.Color]::FromArgb(115, 255, 255, 255),
        [System.Drawing.Color]::FromArgb(30, 0, 30, 75)
    )
    $borderPen = New-Object System.Drawing.Pen($borderBrush, $bwPen)
    $g.DrawPath($borderPen, $tilePath)
    $borderPen.Dispose()
    $borderBrush.Dispose()
    $tilePath.Dispose()

    [float]$cx = $size / 2.0
    [float]$cy = $size / 2.0
    [float]$r = $size * 0.32

    if ($size -ge 48) {
        Draw-YamahaForks -g $g -cx $cx -cy ([float]($cy + ($size * 0.018))) -radius $r -color ([System.Drawing.Color]::FromArgb(55, 0, 28, 72)) -compactTray $false
    }
    Draw-YamahaForks -g $g -cx $cx -cy $cy -radius $r -color ([System.Drawing.Color]::White) -compactTray ($size -le 24)

    $g.Dispose()
    return $bmp
}

function Create-TrayGlyphBitmap {
    param([int]$size, [bool]$lightTheme = $false)
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $fg = if ($lightTheme) { [System.Drawing.Color]::FromArgb(255, 26, 26, 26) } else { [System.Drawing.Color]::FromArgb(255, 255, 255, 255) }
    [float]$cx = $size / 2.0
    [float]$cy = $size / 2.0
    [float]$r = $size * 0.425
    Draw-YamahaForks -g $g -cx $cx -cy $cy -radius $r -color $fg -compactTray $true
    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngStreams = @()
foreach ($sz in $sizes) {
    $bmp = Create-FluentTileBitmap -size $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngStreams += ,@{ Size = $sz; Bytes = $ms.ToArray() }
    $ms.Dispose()
    $bmp.Dispose()
}

$icoPath = Join-Path $assetsDir 'icon.ico'
$fs = New-Object System.IO.FileStream($icoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$pngStreams.Count)

$offset = 6 + (16 * $pngStreams.Count)
foreach ($entry in $pngStreams) {
    $szByte = if ($entry.Size -ge 256) { [byte]0 } else { [byte]$entry.Size }
    $bw.Write($szByte)
    $bw.Write($szByte)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$entry.Bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $entry.Bytes.Length
}
foreach ($entry in $pngStreams) { $bw.Write($entry.Bytes) }
$bw.Close()
$fs.Close()

if ($Preview) {
    $sheetPath = Join-Path $env:TEMP 'yamaha_logo_check.png'
    $sheet = New-Object System.Drawing.Bitmap(520, 220, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $sg = [System.Drawing.Graphics]::FromImage($sheet)
    $sg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $sg.Clear([System.Drawing.Color]::FromArgb(255, 32, 32, 32))

    $app128 = Create-FluentTileBitmap -size 128
    $sg.DrawImage($app128, 24, 46, 128, 128)
    $app128.Dispose()

    $tbBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 24, 24, 24))
    $sg.FillRectangle($tbBrush, 180, 30, 315, 72)
    $tbBrush.Dispose()
    $x = 198
    foreach ($s in @(16, 20, 24, 32, 64)) {
        $tbBmp = Create-TrayGlyphBitmap -size $s -lightTheme $false
        $sg.DrawImage($tbBmp, $x, [int](66 - $s / 2), $s, $s)
        $tbBmp.Dispose()
        $x += $s + 22
    }

    $ltBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 238, 242, 248))
    $sg.FillRectangle($ltBrush, 180, 118, 315, 72)
    $ltBrush.Dispose()
    $x = 198
    foreach ($s in @(16, 20, 24, 32, 64)) {
        $tbBmp = Create-TrayGlyphBitmap -size $s -lightTheme $true
        $sg.DrawImage($tbBmp, $x, [int](154 - $s / 2), $s, $s)
        $tbBmp.Dispose()
        $x += $s + 22
    }

    $sg.Dispose()
    $sheet.Save($sheetPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
    Write-Host "Generated preview: $sheetPath"
}

Write-Host "Generated $icoPath"

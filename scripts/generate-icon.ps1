param(
    [switch]$Preview
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$assetsDir = Join-Path $root 'assets'
if (-not (Test-Path $assetsDir)) { New-Item -ItemType Directory -Path $assetsDir | Out-Null }

function Create-LetterYPath {
    param(
        [float]$cx,
        [float]$cy,
        [float]$scale
    )

    # Clean geometric Windows 11 (Segoe UI Variable / Fluent) letter Y
    # Normalized coordinates roughly in [-0.5, +0.5]
    [float]$topY = $cy - ($scale * 0.43)
    [float]$botY = $cy + ($scale * 0.44)
    [float]$armOuterX = $scale * 0.39
    [float]$armStrokeX = $scale * 0.145
    [float]$stemHalfW = $scale * 0.082
    [float]$vInnerY = $cy - ($scale * 0.035)
    [float]$vOuterY = $cy + ($scale * 0.085)

    $pts = @(
        (New-Object System.Drawing.PointF([float]($cx - $armOuterX), $topY)),
        (New-Object System.Drawing.PointF([float]($cx - $armOuterX + $armStrokeX), $topY)),
        (New-Object System.Drawing.PointF($cx, $vInnerY)),
        (New-Object System.Drawing.PointF([float]($cx + $armOuterX - $armStrokeX), $topY)),
        (New-Object System.Drawing.PointF([float]($cx + $armOuterX), $topY)),
        (New-Object System.Drawing.PointF([float]($cx + $stemHalfW), $vOuterY)),
        (New-Object System.Drawing.PointF([float]($cx + $stemHalfW), $botY)),
        (New-Object System.Drawing.PointF([float]($cx - $stemHalfW), $botY)),
        (New-Object System.Drawing.PointF([float]($cx - $stemHalfW), $vOuterY))
    )

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddPolygon($pts)
    return $path
}

function Create-TransparentYBitmap {
    param(
        [int]$size,
        [bool]$lightTheme = $false,
        [bool]$forAppIcon = $false
    )

    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    [float]$cx = $size / 2.0
    [float]$cy = $size / 2.0
    [float]$scale = if ($forAppIcon) { $size * 0.92 } else { $size * 0.90 }

    if ($forAppIcon) {
        # Transparent background + subtle soft shadow + crisp Windows 11 Fluent white/ice-tinted Y
        if ($size -ge 32) {
            [float]$off = [Math]::Max(1.0, ($size * 0.025))
            $shadowPath = Create-LetterYPath -cx $cx -cy ([float]($cy + $off)) -scale $scale
            $shadowBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(95, 0, 0, 0))
            $g.FillPath($shadowBrush, $shadowPath)
            $shadowBrush.Dispose()
            $shadowPath.Dispose()
        }

        $yPath = Create-LetterYPath -cx $cx -cy $cy -scale $scale
        $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            (New-Object System.Drawing.PointF([float]0.0, [float]0.0)),
            (New-Object System.Drawing.PointF([float]0.0, [float]$size)),
            [System.Drawing.Color]::FromArgb(255, 255, 255, 255),
            [System.Drawing.Color]::FromArgb(255, 218, 228, 240)
        )
        $g.FillPath($grad, $yPath)
        $grad.Dispose()

        # Subtle outline so white Y stays visible on light Explorer backgrounds too
        [float]$outlineW = [Math]::Max(1.0, ($size * 0.022))
        $outlinePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(90, 20, 24, 30), $outlineW)
        $outlinePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $g.DrawPath($outlinePen, $yPath)
        $outlinePen.Dispose()
        $yPath.Dispose()
    }
    else {
        $fg = if ($lightTheme) { [System.Drawing.Color]::FromArgb(255, 26, 26, 26) } else { [System.Drawing.Color]::FromArgb(255, 255, 255, 255) }
        $yPath = Create-LetterYPath -cx $cx -cy $cy -scale $scale
        $brush = New-Object System.Drawing.SolidBrush($fg)
        $g.FillPath($brush, $yPath)
        $brush.Dispose()
        $yPath.Dispose()
    }

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngStreams = @()
foreach ($sz in $sizes) {
    $bmp = Create-TransparentYBitmap -size $sz -forAppIcon $true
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
    $sheetPath = Join-Path $env:TEMP 'yamaha_y_logo_check.png'
    $sheet = New-Object System.Drawing.Bitmap(520, 220, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $sg = [System.Drawing.Graphics]::FromImage($sheet)
    $sg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $sg.Clear([System.Drawing.Color]::FromArgb(255, 34, 38, 44))

    $app128 = Create-TransparentYBitmap -size 128 -forAppIcon $true
    $sg.DrawImage($app128, 24, 46, 128, 128)
    $app128.Dispose()

    $tbBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 24, 24, 24))
    $sg.FillRectangle($tbBrush, 180, 30, 315, 72)
    $tbBrush.Dispose()
    $x = 198
    foreach ($s in @(16, 20, 24, 32, 64)) {
        $tbBmp = Create-TransparentYBitmap -size $s -lightTheme $false -forAppIcon $false
        $sg.DrawImage($tbBmp, $x, [int](66 - $s / 2), $s, $s)
        $tbBmp.Dispose()
        $x += $s + 22
    }

    $ltBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 238, 242, 248))
    $sg.FillRectangle($ltBrush, 180, 118, 315, 72)
    $ltBrush.Dispose()
    $x = 198
    foreach ($s in @(16, 20, 24, 32, 64)) {
        $tbBmp = Create-TransparentYBitmap -size $s -lightTheme $true -forAppIcon $false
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

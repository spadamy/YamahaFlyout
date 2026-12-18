param(
    [switch]$Preview
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$assetsDir = Join-Path $root 'assets'
if (-not (Test-Path $assetsDir)) { New-Item -ItemType Directory -Path $assetsDir | Out-Null }

function Draw-FrontSpeaker {
    param(
        [System.Drawing.Graphics]$g,
        [float]$cx,
        [float]$cy,
        [float]$scale,
        [System.Drawing.Color]$color,
        [bool]$forAppIcon = $false
    )

    [float]$cabW = $scale * 0.68
    [float]$cabH = $scale * 0.90
    [float]$x = $cx - ($cabW / 2.0)
    [float]$y = $cy - ($cabH / 2.0)
    [float]$corner = [Math]::Max(2.0, ($scale * 0.125))
    [float]$stroke = [Math]::Max(1.85, ($scale * 0.105))

    [float]$d = $corner * 2.0
    $cabPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $cabPath.AddArc($x, $y, $d, $d, 180, 90)
    $cabPath.AddArc([float]($x + $cabW - $d), $y, $d, $d, 270, 90)
    $cabPath.AddArc([float]($x + $cabW - $d), [float]($y + $cabH - $d), $d, $d, 0, 90)
    $cabPath.AddArc($x, [float]($y + $cabH - $d), $d, $d, 90, 90)
    $cabPath.CloseFigure()

    # Optional subtle drop shadow for large Explorer icon (background stays 100% transparent)
    if ($forAppIcon -and $scale -ge 30) {
        [float]$shOff = [Math]::Max(1.0, ($scale * 0.025))
        $shPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(85, 0, 0, 0), [float]($stroke * 1.1))
        $shPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $state = $g.Save()
        $g.TranslateTransform([float]0.0, $shOff)
        $g.DrawPath($shPen, $cabPath)
        $g.Restore($state)
        $shPen.Dispose()
    }

    # Cabinet outline (bold Windows-style stroke)
    $pen = New-Object System.Drawing.Pen($color, $stroke)
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($pen, $cabPath)
    $cabPath.Dispose()

    # Upper tweeter (bold dot at small sizes, crisp bold ring with clean separation at larger sizes)
    [float]$twY = $y + ($cabH * 0.24)
    [float]$twR = $scale * 0.082
    if ($scale -le 24) {
        $twBrush = New-Object System.Drawing.SolidBrush($color)
        [float]$dotR = [Math]::Max(1.55, ($scale * 0.092))
        $g.FillEllipse($twBrush, [float]($cx - $dotR), [float]($twY - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))
        $twBrush.Dispose()
    }
    else {
        $twPen = New-Object System.Drawing.Pen($color, [Math]::Max(1.65, ($stroke * 0.72)))
        $g.DrawEllipse($twPen, [float]($cx - $twR), [float]($twY - $twR), [float]($twR * 2.0), [float]($twR * 2.0))
        $twPen.Dispose()
    }

    # Lower woofer (bold crisp ring + center dust-cap dot)
    [float]$wfY = $y + ($cabH * 0.675)
    [float]$wfR = $scale * 0.172
    $wfPen = New-Object System.Drawing.Pen($color, [Math]::Max(1.65, ($stroke * 0.78)))
    $g.DrawEllipse($wfPen, [float]($cx - $wfR), [float]($wfY - $wfR), [float]($wfR * 2.0), [float]($wfR * 2.0))
    $wfPen.Dispose()

    [float]$capR = [Math]::Max(1.25, ($scale * 0.058))
    $capBrush = New-Object System.Drawing.SolidBrush($color)
    $g.FillEllipse($capBrush, [float]($cx - $capR), [float]($wfY - $capR), [float]($capR * 2.0), [float]($capR * 2.0))
    $capBrush.Dispose()

    $pen.Dispose()
}

function Create-SpeakerBitmap {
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

    $fg = if ($lightTheme) { [System.Drawing.Color]::FromArgb(255, 26, 26, 26) } else { [System.Drawing.Color]::FromArgb(255, 255, 255, 255) }
    [float]$cx = $size / 2.0
    [float]$cy = $size / 2.0
    [float]$scale = $size * 0.94

    Draw-FrontSpeaker -g $g -cx $cx -cy $cy -scale $scale -color $fg -forAppIcon $forAppIcon

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngStreams = @()
foreach ($sz in $sizes) {
    $bmp = Create-SpeakerBitmap -size $sz -lightTheme $false -forAppIcon $true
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
    $sheetPath = Join-Path $env:TEMP 'yamaha_speaker_logo_check.png'
    $sheet = New-Object System.Drawing.Bitmap(520, 220, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $sg = [System.Drawing.Graphics]::FromImage($sheet)
    $sg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $sg.Clear([System.Drawing.Color]::FromArgb(255, 34, 38, 44))

    $app128 = Create-SpeakerBitmap -size 128 -lightTheme $false -forAppIcon $true
    $sg.DrawImage($app128, 24, 46, 128, 128)
    $app128.Dispose()

    $tbBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 24, 24, 24))
    $sg.FillRectangle($tbBrush, 180, 30, 315, 72)
    $tbBrush.Dispose()
    $x = 198
    foreach ($s in @(16, 20, 24, 32, 64)) {
        $tbBmp = Create-SpeakerBitmap -size $s -lightTheme $false -forAppIcon $false
        $sg.DrawImage($tbBmp, $x, [int](66 - $s / 2), $s, $s)
        $tbBmp.Dispose()
        $x += $s + 22
    }

    $ltBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 238, 242, 248))
    $sg.FillRectangle($ltBrush, 180, 118, 315, 72)
    $ltBrush.Dispose()
    $x = 198
    foreach ($s in @(16, 20, 24, 32, 64)) {
        $tbBmp = Create-SpeakerBitmap -size $s -lightTheme $true -forAppIcon $false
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

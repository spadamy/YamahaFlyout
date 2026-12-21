param(
    [switch]$SkipLiveNetwork,
    [switch]$CiMode
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$exePath = Join-Path $root 'dist\YamahaFlyout.exe'

$script:passed = 0
$script:failed = 0
$script:skipped = 0

function Assert-Test {
    param(
        [string]$Name,
        [bool]$Condition,
        [string]$Detail = ''
    )
    if ($Condition) {
        $script:passed++
        $suffix = if ($Detail) { " ($Detail)" } else { '' }
        Write-Host ("  [PASS] {0}{1}" -f $Name, $suffix) -ForegroundColor Green
    }
    else {
        $script:failed++
        $suffix = if ($Detail) { " — $Detail" } else { '' }
        Write-Host ("  [FAIL] {0}{1}" -f $Name, $suffix) -ForegroundColor Red
    }
}

function Skip-Test {
    param([string]$Name, [string]$Reason)
    $script:skipped++
    Write-Host ("  [SKIP] {0} ({1})" -f $Name, $Reason) -ForegroundColor Yellow
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  Universal Network Audio Flyout — Automated Test Suite" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

# ------------------------------------------------------------------
# 1. Build & Binary Integrity
# ------------------------------------------------------------------
Write-Host "`n[1/10] Build & Binary Integrity" -ForegroundColor White
$exeExists = Test-Path $exePath
Assert-Test "Executable exists at dist\YamahaFlyout.exe" $exeExists
if (-not $exeExists) {
    Write-Host "Building dist\YamahaFlyout.exe first..." -ForegroundColor Yellow
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1')
    $exeExists = Test-Path $exePath
    Assert-Test "Build succeeded" $exeExists
}
$exeItem = Get-Item $exePath
Assert-Test "Executable size is compact (< 250 KB)" ($exeItem.Length -gt 40KB -and $exeItem.Length -lt 250KB) ("{0:N1} KB" -f ($exeItem.Length / 1KB))

$asmBytes = [System.IO.File]::ReadAllBytes($exePath)
$asm = [System.Reflection.Assembly]::Load($asmBytes)
Assert-Test "Assembly loads cleanly in CLR" ($null -ne $asm)

$nonPublicStatic = [System.Reflection.BindingFlags]'NonPublic, Static'
$publicStatic = [System.Reflection.BindingFlags]'Public, Static'

# ------------------------------------------------------------------
# 2. MiniJson Unit Tests
# ------------------------------------------------------------------
Write-Host "`n[2/10] MiniJson Unit Tests" -ForegroundColor White
$tJson = $asm.GetType("YamahaFlyout.MiniJson")
$mParse = $tJson.GetMethod("ParseObject", $publicStatic)
$mGetStr = $tJson.GetMethod("GetString", $publicStatic)
$mGetInt = $tJson.GetMethod("GetInt", $publicStatic)
$mGetDbl = $tJson.GetMethod("GetDouble", $publicStatic)
$mGetBool = $tJson.GetMethod("GetBool", $publicStatic)
$mGetObj = $tJson.GetMethod("GetObject", $publicStatic)
$mGetArr = $tJson.GetMethod("GetArray", $publicStatic)
$mEsc = $tJson.GetMethod("EscapeString", $publicStatic)

$sampleJson = '{"response_code":0,"power":"on","volume":99,"mute":false,"actual_volume":{"mode":"db","value":-31.5,"unit":"dB"},"track":"Zażółć \"gęślą\" \u0142\u00f3d\u017a","arr":[1,2,3]}'
$parsed = $mParse.Invoke($null, @($sampleJson))
Assert-Test "Parses nested JSON payload" ($null -ne $parsed)
Assert-Test "Reads integer field (volume=99)" ($mGetInt.Invoke($null, @($parsed, "volume", -1)) -eq 99)
Assert-Test "Reads boolean field (mute=false)" ($mGetBool.Invoke($null, @($parsed, "mute", $true)) -eq $false)
$arrVal = $mGetArr.Invoke($null, @($parsed, "arr"))
Assert-Test "Reads JSON array via GetArray (len=3)" ($null -ne $arrVal -and $arrVal.Count -eq 3)
$actualObj = $mGetObj.Invoke($null, @($parsed, "actual_volume"))
Assert-Test "Reads nested object negative double (-31.5)" ([Math]::Abs($mGetDbl.Invoke($null, @($actualObj, "value", 0.0)) - (-31.5)) -lt 0.001)
$trackVal = $mGetStr.Invoke($null, @($parsed, "track", ""))
Assert-Test "Unescapes quotes and Unicode (\u0142\u00f3d\u017a -> łódź)" ($trackVal -eq 'Zażółć "gęślą" łódź') $trackVal
$escOut = $mEsc.Invoke($null, @('D:\Audio"Test' + "`nline2"))
Assert-Test "Escapes backslashes, quotes, and newlines" ($escOut -eq 'D:\\Audio\"Test\nline2')
$badParsed = $mParse.Invoke($null, @("{broken json :::"))
Assert-Test "Handles malformed JSON without throwing" $true

# ------------------------------------------------------------------
# 3. Security & Anti-SSRF Validation Tests
# ------------------------------------------------------------------
Write-Host "`n[3/10] Security & Anti-SSRF Tests" -ForegroundColor White
$tCfg = $asm.GetType("YamahaFlyout.AppConfig")
$mIsLan = $tCfg.GetMethod("IsPrivateLanIpv4", $publicStatic)
$mSanPath = $tCfg.GetMethod("SanitizeLocalPath", $publicStatic)

$validLan = @("192.168.1.50", "192.168.1.1", "10.0.0.5", "172.16.0.1", "172.31.255.254")
$allValidOk = $true
foreach ($ip in $validLan) {
    if (-not $mIsLan.Invoke($null, @($ip))) { $allValidOk = $false }
}
Assert-Test "Accepts valid RFC 1918 LAN IPv4 addresses" $allValidOk

$blockedIps = @("8.8.8.8", "1.1.1.1", "127.0.0.1", "169.254.169.254", "172.15.0.1", "172.32.0.1", "0.0.0.0", "::1", "google.com", "", "192.168.1.999")
$allBlockedOk = $true
foreach ($ip in $blockedIps) {
    if ($mIsLan.Invoke($null, @($ip))) { $allBlockedOk = $false; Write-Host "    Unexpectedly allowed: $ip" -ForegroundColor Red }
}
Assert-Test "Rejects public, loopback, cloud-metadata, and malformed IPs" $allBlockedOk
Assert-Test "SanitizeLocalPath blocks traversal & CRLF injection" ($mSanPath.Invoke($null, @("/../../etc/passwd")) -eq "" -and $mSanPath.Invoke($null, @("/ok`r`nHost: evil")) -eq "")

$tClient = $asm.GetType("YamahaFlyout.NetworkAudioClient")
$tDev = $asm.GetType("YamahaFlyout.AudioDevice")
$cliSec = [Activator]::CreateInstance($tClient)
$mockDev = [Activator]::CreateInstance($tDev)
$mockDev.IpAddress = "192.168.1.50"
$mockDev.Port = 80
$mockDev.Protocol = "musiccast"
$tClient.GetMethod("Configure").Invoke($cliSec, @($mockDev))

$badArtPaths = @("/etc/passwd", "http://evil.example/a.jpg", "http://192.168.1.99/other.jpg", "/YamahaRemoteControl/../../secret", "")
$artBlockedOk = $true
foreach ($bp in $badArtPaths) {
    $tArt = $tClient.GetMethod("FetchAlbumArtAsync").Invoke($cliSec, @($bp))
    $tArt.Wait(1000) | Out-Null
    if ($null -ne $tArt.Result) { $artBlockedOk = $false }
}
Assert-Test "AlbumArt anti-SSRF blocks cross-host, path traversal & external URLs" $artBlockedOk

$mSanInput = $tClient.GetMethod("SanitizeInputId", $nonPublicStatic)
$badInputs = @("", "../hdmi1", "hdmi1`r`nHost: evil", "hdmi1&power=standby", "hdmi1?x=1")
$inputSanOk = $true
foreach ($bi in $badInputs) {
    if ($mSanInput.Invoke($null, @($bi, "musiccast")) -ne "") { $inputSanOk = $false }
}
if ($mSanInput.Invoke($null, @("hdmi2", "musiccast")) -ne "hdmi2") { $inputSanOk = $false }
Assert-Test "SanitizeInputId blocks query/CRLF/path injection while allowing valid input IDs" $inputSanOk

$tState = $asm.GetType("YamahaFlyout.AudioState")
$mCanon = $tState.GetMethod("FormatCanonicalInputName", $publicStatic)
$mMeaningful = $tState.GetMethod("IsMeaningfulCustomName", $publicStatic)
$inputFmtOk = (
    $mCanon.Invoke($null, @("hdmi2")) -eq "HDMI 2" -and
    $mCanon.Invoke($null, @("HDMI_3")) -eq "HDMI 3" -and
    $mCanon.Invoke($null, @("audio5")) -eq "Audio 5" -and
    (-not $mMeaningful.Invoke($null, @("hdmi2", "HDMI 2", "."))) -and
    (-not $mMeaningful.Invoke($null, @("audio1", "Audio 1", "AUDIO1"))) -and
    ($mMeaningful.Invoke($null, @("hdmi3", "HDMI 3", "Player:2"))) -and
    ($mMeaningful.Invoke($null, @("audio5", "Audio 5", "DENON")))
)
Assert-Test "Input name formatter filters placeholders ('.') and preserves custom/CEC device names" $inputFmtOk

# ------------------------------------------------------------------
# 4. Universal UPnP / HTTP Chunked / XML Protocol Parser Tests
# ------------------------------------------------------------------
Write-Host "`n[4/10] UPnP, HTTP/1.1 Chunked & XML Parser Tests" -ForegroundColor White
$mFindHdr = $tClient.GetMethod("FindHeaderEnd", $nonPublicStatic)
$mDecodeChunked = $tClient.GetMethod("DecodeChunked", $nonPublicStatic)
$mExtractXml = $tClient.GetMethod("ExtractXmlTag", $nonPublicStatic)
$mFindSvc = $tClient.GetMethod("FindUpnpServiceControlUrl", $nonPublicStatic)
$mResolveCtrl = $tClient.GetMethod("ResolveUpnpControlPath", $nonPublicStatic)
$mParseHms = $tClient.GetMethod("ParseHmsToSeconds", $nonPublicStatic)
$mFormatHms = $tClient.GetMethod("FormatSecondsAsHms", $nonPublicStatic)
$mDecodeEnt = $tClient.GetMethod("DecodeXmlEntities", $nonPublicStatic)

$httpSample = [System.Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nTransfer-Encoding: chunked`r`n`r`n5`r`nHello`r`n6`r`n World`r`n0`r`n`r`n")
$hdrEnd = $mFindHdr.Invoke($null, @(,$httpSample))
Assert-Test "FindHeaderEnd locates CRLFCRLF boundary" ($hdrEnd -gt 0)
$decodedBytes = $mDecodeChunked.Invoke($null, @($httpSample, ($hdrEnd + 4), ($httpSample.Length - $hdrEnd - 4)))
$decodedText = [System.Text.Encoding]::UTF8.GetString($decodedBytes)
Assert-Test "DecodeChunked reassembles multi-chunk HTTP body" ($decodedText -eq "Hello World") $decodedText

$upnpDesc = '<root><device><friendlyName>Sonos &amp; Beam</friendlyName><serviceList><service><serviceType>urn:schemas-upnp-org:service:RenderingControl:1</serviceType><controlURL>MediaRenderer/RenderingControl/Control</controlURL></service><service><serviceType>urn:schemas-upnp-org:service:AVTransport:1</serviceType><controlURL>/upnp/control/AVTransport1</controlURL></service></serviceList></device></root>'
$rcUrl = $mFindSvc.Invoke($null, @($upnpDesc, "RenderingControl"))
$avUrl = $mFindSvc.Invoke($null, @($upnpDesc, "AVTransport"))
Assert-Test "FindUpnpServiceControlUrl extracts RenderingControl & AVTransport" ($rcUrl -eq "MediaRenderer/RenderingControl/Control" -and $avUrl -eq "/upnp/control/AVTransport1")
$resolvedRel = $mResolveCtrl.Invoke($null, @("/xml/device_description.xml", "MediaRenderer/RenderingControl/Control"))
Assert-Test "ResolveUpnpControlPath resolves relative control URLs" ($resolvedRel -eq "/xml/MediaRenderer/RenderingControl/Control") $resolvedRel
Assert-Test "HMS time parser/formatter round-trip (01:02:03 <-> 3723s)" ($mParseHms.Invoke($null, @("01:02:03")) -eq 3723 -and $mFormatHms.Invoke($null, @(3723)) -eq "01:02:03")
Assert-Test "DecodeXmlEntities unescapes XML entities" ($mDecodeEnt.Invoke($null, @("Sonos &amp; Beam")) -eq "Sonos & Beam")

$sampleXml = '<YAMAHA_AV rsp="GET" RC="0"><Main_Zone><Basic_Status><Power_Control><Power>On</Power></Power_Control><Volume><Lvl><Val>-310</Val></Lvl><Mute>Off</Mute></Volume></Basic_Status></Main_Zone></YAMAHA_AV>'
Assert-Test "ExtractXmlTag parses legacy XML Power & Volume" ($mExtractXml.Invoke($null, @($sampleXml, "Power")) -eq "On" -and $mExtractXml.Invoke($null, @($sampleXml, "Val")) -eq "-310")

# ------------------------------------------------------------------
# 5. Live Universal Multi-Device LAN Discovery & Read-Only Tests
# ------------------------------------------------------------------
Write-Host "`n[5/10] Live Universal Multi-Device Network Integration (Read-Only)" -ForegroundColor White
if ($SkipLiveNetwork -or $CiMode) {
    Skip-Test "Live multi-device SSDP & protocol queries" "skipped in offline/CI mode"
}
else {
    $cliLive = [Activator]::CreateInstance($tClient)
    $swDisc = [System.Diagnostics.Stopwatch]::StartNew()
    $discTask = $tClient.GetMethod("DiscoverAllAsync").Invoke($cliLive, @(2200))
    $discTask.Wait(7000) | Out-Null
    $swDisc.Stop()
    $devs = $discTask.Result
    $devSummary = ($devs | ForEach-Object { "$($_.DisplayName) [$($_.ProtocolLabel)]" }) -join ", "
    Assert-Test "Universal SSDP discovers controllable audio devices on LAN" ($null -ne $devs -and $devs.Count -ge 1) ("Found $($devs.Count) in $($swDisc.ElapsedMilliseconds)ms: $devSummary")

    foreach ($d in $devs) {
        $tClient.GetMethod("Configure").Invoke($cliLive, @($d))
        $swFetch = [System.Diagnostics.Stopwatch]::StartNew()
        $stTask = $tClient.GetMethod("FetchStateAsync").Invoke($cliLive, @($true))
        $stTask.Wait(4500) | Out-Null
        $swFetch.Stop()
        $st = $stTask.Result
        Assert-Test "Live read-only FetchStateAsync works on $($d.DisplayName) [$($d.ProtocolLabel)]" ($st.Connected -eq $true) ("Power=$($st.IsPoweredOn) SupportsPower=$($st.SupportsPower) Vol=$($st.FormatVolumeDisplay()) ($($st.Volume)/$($st.MaxVolume)) in $($swFetch.ElapsedMilliseconds)ms")
        if ($st.SupportsInputSwitch) {
            $inpTask = $tClient.GetMethod("FetchInputsAsync").Invoke($cliLive, @($true))
            $inpTask.Wait(4500) | Out-Null
            $inps = $inpTask.Result
            $inpPreview = ($inps | Select-Object -First 6 | ForEach-Object { $_.DisplayLabel }) -join ", "
            Assert-Test "Live read-only FetchInputsAsync discovers inputs on $($d.DisplayName)" ($null -ne $inps -and $inps.Count -ge 2) ("$($inps.Count) inputs: $inpPreview...")
        }
    }
}

# ------------------------------------------------------------------
# 6. Windows SMTC Streaming Platform Tests
# ------------------------------------------------------------------
Write-Host "`n[6/10] Windows SMTC Streaming Platform Tests" -ForegroundColor White
$tBridge = $asm.GetType("YamahaFlyout.WindowsMediaBridge")
$mFormatApp = $tBridge.GetMethod("FormatAppName", $nonPublicStatic)
$appMap = @{
    "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" = "Spotify"
    "OperaGX.exe" = "Opera GX"
    "chrome.exe" = "Chrome"
    "msedge.exe" = "Edge"
    "AppleInc.AppleMusicWin!App" = "Apple Music"
    "TIDAL.exe" = "TIDAL"
    "vlc.exe" = "VLC"
}
$mapOk = $true
foreach ($k in $appMap.Keys) {
    $got = $mFormatApp.Invoke($null, @($k))
    if ($got -ne $appMap[$k]) { $mapOk = $false }
}
Assert-Test "FormatAppName maps major streaming apps & browsers cleanly" $mapOk

$bridge = [Activator]::CreateInstance($tBridge)
$smtcTask = $tBridge.GetMethod("QueryAsync").Invoke($bridge, $null)
$smtcTask.Wait(4000) | Out-Null
$snap = $smtcTask.Result
$smtcDetail = if ($snap.HasSession) { "$($snap.AppDisplayName): $($snap.Title) - $($snap.Artist) [$($snap.PlaybackStatus)] $($snap.PositionSec)/$($snap.DurationSec)s" } else { "no active Windows media session right now" }
Assert-Test "Live Windows SMTC QueryAsync executes without error" ($null -ne $snap) $smtcDetail

if ($snap.HasSession) {
    $thumbTask = $tBridge.GetMethod("FetchThumbnailBytesAsync").Invoke($bridge, $null)
    $thumbTask.Wait(4000) | Out-Null
    $tBytes = $thumbTask.Result
    Assert-Test "Fetches album art / thumbnail bytes from SMTC" ($null -ne $tBytes -and $tBytes.Length -gt 200) ("$($tBytes.Length) bytes")
}
$tBridge.GetMethod("ReleaseIdleResources").Invoke($bridge, $null)

# ------------------------------------------------------------------
# 7. Icon, Logo Transparency & Theme Tests
# ------------------------------------------------------------------
Write-Host "`n[7/10] Graphics, Speaker Logo Transparency & Theme Tests" -ForegroundColor White
Add-Type -AssemblyName System.Drawing
$tLogo = $asm.GetType("YamahaFlyout.YamahaLogo")
$mCreateIcon = $tLogo.GetMethod("CreateTrayIcon", $publicStatic)

$iconsOk = $true
foreach ($sz in @(16, 20, 24, 32)) {
    foreach ($light in @($false, $true)) {
        $ico = $mCreateIcon.Invoke($null, @($sz, $light, $true, $false, $true))
        if ($null -eq $ico) { $iconsOk = $false; continue }
        $bmp = $ico.ToBitmap()
        $cornerA = $bmp.GetPixel(0, 0).A
        $hasVisible = $false
        for ($py = 0; $py -lt $bmp.Height -and -not $hasVisible; $py++) {
            for ($px = 0; $px -lt $bmp.Width; $px++) {
                if ($bmp.GetPixel($px, $py).A -gt 200) { $hasVisible = $true; break }
            }
        }
        $bmp.Dispose()
        $ico.Dispose()
        if ($cornerA -ne 0 -or -not $hasVisible) { $iconsOk = $false }
    }
}
Assert-Test "4x supersampled speaker tray icon renders crisp & transparent at 16/20/24/32px (Dark+Light)" $iconsOk

# Verify tray icon is always full-opacity pure white (A=255, R=255) in ON, Standby, and Disconnected states
$alwaysWhiteOk = $true
$stateDetails = @()
foreach ($stCase in @(
    @{ Name="ON"; on=$true; conn=$true },
    @{ Name="Standby"; on=$false; conn=$true },
    @{ Name="Disconnected"; on=$false; conn=$false }
)) {
    $tIco = $mCreateIcon.Invoke($null, @(16, $false, $stCase.on, $false, $stCase.conn))
    $tBmp = $tIco.ToBitmap()
    $maxA = 0; $maxR = 0
    for ($py = 0; $py -lt $tBmp.Height; $py++) {
        for ($px = 0; $px -lt $tBmp.Width; $px++) {
            $pxCol = $tBmp.GetPixel($px, $py)
            if ($pxCol.A -gt $maxA) { $maxA = $pxCol.A }
            if ($pxCol.A -gt 200 -and $pxCol.R -gt $maxR) { $maxR = $pxCol.R }
        }
    }
    $tBmp.Dispose()
    $tIco.Dispose()
    $stateDetails += "$($stCase.Name):A=$maxA,R=$maxR"
    if ($maxA -lt 254 -or $maxR -lt 254) { $alwaysWhiteOk = $false }
}
Assert-Test "Tray icon stays full-opacity crisp white in ON, Standby, and Disconnected states" $alwaysWhiteOk ($stateDetails -join " | ")

# Verify 16x16 tray icon uses exact 1px crisp vertical cabinet strokes (matching native Windows 11 icons)
$thinIco = $mCreateIcon.Invoke($null, @(16, $false, $true, $false, $true))
$thinBmp = $thinIco.ToBitmap()
$exact1px = (
    $thinBmp.GetPixel(1, 7).A -eq 0 -and
    $thinBmp.GetPixel(2, 7).A -eq 255 -and
    $thinBmp.GetPixel(3, 7).A -eq 0 -and
    $thinBmp.GetPixel(11, 7).A -eq 0 -and
    $thinBmp.GetPixel(12, 7).A -eq 255 -and
    $thinBmp.GetPixel(13, 7).A -eq 0 -and
    $thinBmp.GetPixel(7, 0).A -eq 255 -and
    $thinBmp.GetPixel(7, 1).A -eq 0 -and
    $thinBmp.GetPixel(7, 15).A -eq 255 -and
    $thinBmp.GetPixel(7, 14).A -eq 0
)
$thinBmp.Dispose()
$thinIco.Dispose()
Assert-Test "16x16 tray icon has exact pixel-snapped 1px cabinet lines matching Windows 11 icons" $exact1px

$icoFile = Join-Path $root 'assets\icon.ico'
$icoBytes = [System.IO.File]::ReadAllBytes($icoFile)
$icoCount = [BitConverter]::ToUInt16($icoBytes, 4)
Assert-Test "assets\icon.ico contains all 7 PNG resolutions (16..256px)" ($icoCount -eq 7) ("$icoCount sizes, $([Math]::Round($icoBytes.Length/1KB,1)) KB")

$tTheme = $asm.GetType("YamahaFlyout.WindowsTheme")
$theme = $tTheme.GetMethod("ReadCurrent", $publicStatic).Invoke($null, $null)
Assert-Test "WindowsTheme reads live Accent Color & polarity" ($null -ne $theme -and $theme.Accent.A -eq 255) ("Dark=$($theme.IsDark), Accent=#$($theme.Accent.R.ToString('X2'))$($theme.Accent.G.ToString('X2'))$($theme.Accent.B.ToString('X2'))")

# ------------------------------------------------------------------
# 8. Windows 11 Taskbar Pinning & Folder Icon Tests
# ------------------------------------------------------------------
Write-Host "`n[8/10] Windows 11 Taskbar Pinning & Folder Icon Tests" -ForegroundColor White
if ($CiMode) {
    Skip-Test "Taskbar NotifyIconSettings & local folder desktop.ini" "CI mode"
}
else {
    $promotedFound = $false
    Get-ChildItem "HKCU:\Control Panel\NotifyIconSettings" -ErrorAction SilentlyContinue | ForEach-Object {
        $prop = Get-ItemProperty $_.PSPath
        if ($prop.ExecutablePath -eq $exePath -and $prop.IsPromoted -eq 1) {
            $promotedFound = $true
        }
    }
    Assert-Test "Tray icon promoted next to '^' (IsPromoted=1 in NotifyIconSettings)" $promotedFound

    $folderAttr = (Get-Item $root).Attributes
    $iniExists = Test-Path (Join-Path $root 'desktop.ini')
    Assert-Test "Folder D:\YamahaFlyout configured with custom speaker icon (desktop.ini + ReadOnly)" ($iniExists -and ($folderAttr -band [IO.FileAttributes]::ReadOnly))
}

# ------------------------------------------------------------------
# 9. Live Process Resource, Stability & Single-Instance Tests
# ------------------------------------------------------------------
Write-Host "`n[9/10] Live Process Stability, Single-Instance & Idle Resource Tests" -ForegroundColor White
if ($CiMode) {
    Skip-Test "Live tray process RAM/CPU/Single-Instance checks" "CI mode"
}
else {
    $proc = Get-Process -Name "YamahaFlyout" -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $proc) {
        Start-Process -FilePath $exePath
        Start-Sleep -Seconds 2
        $proc = Get-Process -Name "YamahaFlyout" -ErrorAction SilentlyContinue | Select-Object -First 1
    }
    Assert-Test "YamahaFlyout process is running" ($null -ne $proc) ("PID=$($proc.Id)")

    if ($proc) {
        $countBefore = (Get-Process -Name "YamahaFlyout" -ErrorAction SilentlyContinue).Count
        Assert-Test "Single-instance active (exactly 1 running process)" ($countBefore -eq 1)

        $proc.Refresh()
        $c1 = $proc.CPU
        Start-Sleep -Seconds 3
        $proc.Refresh()
        $c2 = $proc.CPU
        $cpuDelta = [Math]::Round($c2 - $c1, 4)
        $wsMb = [Math]::Round($proc.WorkingSet64 / 1MB, 2)
        $privMb = [Math]::Round($proc.PrivateMemorySize64 / 1MB, 2)
        $modCount = $proc.Modules.Count

        Assert-Test "Zero idle CPU over 3 seconds (< 0.02s)" ($cpuDelta -lt 0.02) ("delta=${cpuDelta}s")
        Assert-Test "Ultra-low idle Working Set RAM (< 8 MB)" ($wsMb -lt 8.0) ("${wsMb} MB")
        Assert-Test "Compact Private Memory (< 32 MB)" ($privMb -lt 32.0) ("${privMb} MB")
        Assert-Test "Zero WPF/DirectX modules loaded" ($null -eq ($proc.Modules | Where-Object { $_.ModuleName -match 'Presentation|wpfgfx|d3d' })) ("$modCount total modules")
    }

    $recentCrashes = Get-WinEvent -LogName Application -MaxEvents 20 -ErrorAction SilentlyContinue | Where-Object {
        $_.TimeCreated -gt (Get-Date).AddMinutes(-10) -and $_.LevelDisplayName -eq 'Error' -and $_.Message -like '*YamahaFlyout*'
    }
    Assert-Test "Zero Windows Application Error / CLR crash events in last 10 min" ($null -eq $recentCrashes)
}

# ------------------------------------------------------------------
# 10. GitHub Readiness & Privacy Audit
# ------------------------------------------------------------------
Write-Host "`n[10/10] GitHub Readiness & Privacy Audit" -ForegroundColor White
$gitOk = Test-Path (Join-Path $root '.git')
Assert-Test "Git repository initialized" $gitOk

$prevDir = Get-Location
Set-Location $root
$srcIps = git grep -E "\b192\.168\.[0-9]+\.[0-9]+\b" -- "src/*" 2>$null | Where-Object { $_ -notmatch "192\.168\.1\.50" }
Assert-Test "Zero personal LAN IP addresses hardcoded in src/*" ([string]::IsNullOrEmpty(($srcIps -join "")))

$trackedBin = git ls-files "dist/*" "desktop.ini" "config.json" 2>$null
Assert-Test "Build artifacts (dist/), config.json, and desktop.ini are properly git-ignored" ([string]::IsNullOrEmpty(($trackedBin -join "")))
Set-Location $prevDir

# ------------------------------------------------------------------
# Summary
# ------------------------------------------------------------------
Write-Host "`n============================================================" -ForegroundColor Cyan
$sumColor = if ($script:failed -eq 0) { 'Green' } else { 'Red' }
Write-Host ("  RESULTS: {0} PASSED | {1} FAILED | {2} SKIPPED" -f $script:passed, $script:failed, $script:skipped) -ForegroundColor $sumColor
Write-Host "============================================================" -ForegroundColor Cyan

if ($script:failed -gt 0) { exit 1 }

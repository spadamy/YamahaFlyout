$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fwDir = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fwDir 'csc.exe'

if (-not (Test-Path $csc)) {
    throw "Built-in Windows C# compiler not found at $csc"
}

$distDir = Join-Path $root 'dist'
if (-not (Test-Path $distDir)) {
    New-Item -ItemType Directory -Path $distDir | Out-Null
}

$icon = Join-Path $root 'assets\icon.ico'
if (-not (Test-Path $icon)) {
    Write-Host 'Generating assets\icon.ico ...' -ForegroundColor Cyan
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'scripts\generate-icon.ps1')
}

$outExe = Join-Path $distDir 'YamahaFlyout.exe'
$manifest = Join-Path $root 'src\app.manifest'

$winMetaDir = Join-Path $env:SystemRoot 'System32\WinMetadata'

$refs = @(
    (Join-Path $fwDir 'System.dll'),
    (Join-Path $fwDir 'System.Core.dll'),
    (Join-Path $fwDir 'System.Drawing.dll'),
    (Join-Path $fwDir 'System.Runtime.dll'),
    (Join-Path $fwDir 'System.Windows.Forms.dll'),
    (Join-Path $winMetaDir 'Windows.Foundation.winmd'),
    (Join-Path $winMetaDir 'Windows.Media.winmd'),
    (Join-Path $winMetaDir 'Windows.Storage.winmd')
)

$argsList = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/debug-',
    '/codepage:65001',
    "/win32manifest:$manifest",
    "/out:$outExe"
)

if (Test-Path $icon) {
    $argsList += "/win32icon:$icon"
}

foreach ($r in $refs) {
    $argsList += "/reference:$r"
}

$sources = @(
    'src\AssemblyInfo.cs',
    'src\MiniJson.cs',
    'src\NativeMethods.cs',
    'src\AppConfig.cs',
    'src\YamahaLogo.cs',
    'src\YamahaClient.cs',
    'src\WindowsMediaBridge.cs',
    'src\WindowsTheme.cs',
    'src\FlyoutWindow.cs',
    'src\FluentContextMenu.cs',
    'src\TrayController.cs',
    'src\Program.cs'
) | ForEach-Object { Join-Path $root $_ }

$argsList += $sources

Write-Host 'Building YamahaFlyout.exe ...' -ForegroundColor Cyan
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$info = Get-Item $outExe
Write-Host ("Built successfully: {0} ({1:N1} KB)" -f $info.FullName, ($info.Length / 1KB)) -ForegroundColor Green

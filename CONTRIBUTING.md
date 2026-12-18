# Contributing to Yamaha Flyout

Thank you for your interest in contributing!

## Guiding Principles
1. **Stay focused** — Keep the flyout UI strictly minimal and faithful to Windows 11 Quick Settings (Power, Play/Pause, Skip/Seek, Volume/Mute).
2. **Zero external dependencies** — Keep the project buildable with both Windows built-in `csc.exe` (C# 5.0 syntax) and `.NET 8 SDK` (`YamahaFlyout.csproj`).
3. **Privacy first** — Never add telemetry, analytics, or non-LAN network requests.

## Building & Testing
Run `.\build.ps1` (or `build.bat`) on Windows 10/11 and verify that `dist\YamahaFlyout.exe` compiles cleanly with zero warnings/errors.

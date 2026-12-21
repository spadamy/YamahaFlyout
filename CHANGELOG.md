# Changelog

All notable changes to **Yamaha Flyout** will be documented in this file.

## [1.1.2] - 2026-12-21

### Changed
- Refined the speaker tray icon to use exact pixel-snapped `1px` lines at 16×16 (and matched Windows 11 `1/16` Fluent stroke weight across higher DPI sizes and `assets/icon.ico`), matching the crisp line thickness of the native Windows 11 network/Ethernet and volume icons.

## [1.1.1] - 2026-12-19

### Changed
- Taskbar speaker tray icon now stays pure crisp white (on dark taskbar) / full dark (on light taskbar) at 100% opacity in all power and connection states (ON, Standby, and Disconnected), matching native Windows 11 system tray icons at all times.

## [1.1.0] - 2026-12-19

### Added
- Interactive Windows 11 Fluent input-switcher button directly in the control card footer (in place of the static input label), allowing instant switching between HDMI inputs (PC, consoles, TV), Audio, Bluetooth, USB, and streaming sources on Yamaha MusicCast, Yamaha Legacy XML, and Denon/Marantz AVRs.
- Automatic HDMI-CEC / custom device name detection (`getNameText` + AVR XML fallback) and `Input_Skip` filtering.
- Scrollable frosted Acrylic popup menu with dynamic right-aligned device labels and keyboard shortcut `I` to open the input picker.

### Fixed
- Eliminated GDI+ `Bitmap.GetHicon()` double alpha premultiplication using clean straight-ARGB Win32 `CreateIconIndirect`, restoring crisp native Windows 11 taskbar brightness to the tray icon.
- Added lightweight tray state sync (throttled on-hover refresh + 25s background check with working-set trimming) so the taskbar icon updates automatically when the receiver is turned on or off externally.

## [1.0.0] - 2026-12-18

### Added
- Native Windows 11 Acrylic flyout UI with automatic Dark/Light mode and live Accent Color matching (`AccentPalette`).
- Strictly focused 4-function controls: Power (ON/Standby), Play/Pause, Previous/Next/Seek, and WinUI-3-style Volume slider with Mute and mouse-wheel support.
- Windows-style monochrome Yamaha three-tuning-forks system tray icon + multi-size Windows 11 Fluent `.ico`.
- Automatic Windows 11 taskbar tray promotion (`IsPromoted = 1`) so the icon appears directly next to the `^` chevron.
- Zero-config SSDP LAN auto-discovery for Yamaha MusicCast (YXC JSON) with legacy Yamaha HTTP XML fallback.
- Zero-dependency build via built-in Windows `csc.exe` (`build.bat` / `build.ps1`) plus `.NET 8` `.csproj` and GitHub Actions CI workflow.

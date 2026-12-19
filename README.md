# Yamaha Flyout

> [Polska wersja dokumentacji (README.pl.md)](README.pl.md)

A lightweight, native **Windows 11 Quick-Settings-style taskbar flyout** for controlling **any network-controllable speaker, AV receiver, soundbar, streamer, or smart TV** on your local network — including **Yamaha MusicCast / XML**, **Denon / Marantz**, and **any UPnP / DLNA MediaRenderer** (*Sonos, Samsung, LG, Sony, Philips, Bose, JBL, Harman Kardon, WiiM, KEF, Onkyo, Pioneer, Kodi, Volumio*, and more).

Designed to feel like a built-in part of Windows 11: **two floating frosted-glass Acrylic cards** (a Windows 11 SMTC media card with album art stacked above a Quick Settings control card), live Windows Dark/Light mode and Accent Color matching, crisp solid **Segoe Fluent Icons**, a matching frosted Acrylic context menu, and a minimalist transparent-background Windows-style **front-facing speaker icon** pinned directly on your taskbar next to the `^` chevron.

---

## Features (Focused & Clutter-Free)

Strictly limited to everyday essentials:

- **Power** — Turn receiver ON or switch to Standby via a native Windows 11 Quick Settings accent tile.
- **Play / Pause** — Smart hybrid playback control: shows live track title, artist, and rounded 64×64 album art from **Yamaha MusicCast** (*Spotify Connect, AirPlay, Bluetooth, TIDAL, Qobuz, USB*) **and automatically detects Windows streaming apps via SMTC** (*Spotify, YouTube / YouTube Music in Opera/Chrome/Edge/Firefox, Apple Music, TIDAL, SoundCloud, VLC*) when your receiver is on a PC input like `HDMI`.
- **Previous / Next & Seeking** — Click solid `⏮` / `⏭` glyphs to skip tracks, **press and hold** to fast-rewind / fast-forward (or scrub ±5 s on Windows streaming apps), or click/drag the live progress bar to seek.
- **Volume & Mute** — Authentic Windows 11 Fluent slider (with hover/press thumb animation, mouse-wheel adjustment, and live dB / numeric readout), mute tile, and dynamic speaker button.
- **Input Switcher** — Click the Fluent input button right in the control card footer (or press `I`) to switch between HDMI inputs (PC, consoles, TV), Audio, Bluetooth, USB, and streaming sources, complete with connected device names on Yamaha MusicCast/XML and Denon/Marantz AVRs.

### Windows 11 Integration

- **Pinned on the Taskbar** — Automatically promotes its tray icon next to the `^` overflow chevron on Windows 11 (instead of hiding inside `^`).
- **Windows-Style Front-Facing Speaker Logo** — Crisp DPI-aware transparent-background monochrome speaker icon in the system tray (adapts automatically to dark/light taskbar and subtly dims in Standby) + matching transparent-background `.ico`.
- **Ultra-Lightweight & Zero Dependencies** — Pure native C# / Win32 Acrylic + 32-bit PARGB renderer (zero WPF, zero DirectX/GPU overhead, zero idle background polling, ~2–3 MB idle working set, 0.0% idle CPU). No Electron, no Node.js, no external NuGet packages.
- **Universal Automatic LAN Discovery (SSDP)** — Finds **all** controllable network speakers, soundbars, AV receivers, and TVs on your LAN in parallel, with an instant device switcher inside the frosted Windows 11 options menu (`⚙` / right-click):
  - **Yamaha MusicCast (YXC JSON)** (`RX-V4A`, `RX-V6A`, `RX-A*`, `R-N*`, `WXA-50`, MusicCast speakers)
  - **Yamaha Legacy HTTP XML** (2010–2015 receivers)
  - **Denon / Marantz AVR** (network HTTP control)
  - **Universal UPnP / DLNA `MediaRenderer`** (`RenderingControl` + `AVTransport` — Sonos, Samsung, LG, Sony, WiiM, JBL, Bose, KEF, Onkyo, Pioneer, Kodi, Volumio, etc.)

---

## Quick Start

1. Download `YamahaFlyout.exe` from [Releases](https://github.com/spadamy/YamahaFlyout/releases) (or build it yourself in 2 seconds — see below).
2. Run **`YamahaFlyout.exe`**.
3. The transparent-background front-facing speaker icon appears directly on your taskbar next to `^`.
4. **Left-click** the icon to open the flyout; **Right-click** for quick actions (*Power*, *Mute*, *Discover on LAN*, *Set IP manually*, *Pin next to chevron*, *Start with Windows*, *Exit*).

### Keyboard & Mouse Shortcuts (while flyout is open)

| Input | Action |
| --- | --- |
| `Mouse Wheel` / `↑` `↓` | Volume `+1 dB` / `-1 dB` |
| `M` | Mute / Unmute |
| `Space` | Play / Pause |
| `←` / `→` | Previous / Next track |
| `Hold ⏮ / ⏭` | Fast reverse / Fast forward |
| `P` | Power ON / Standby |
| `I` | Open input switcher menu |
| `Esc` | Close flyout |

---

## Building from Source

### Option 1 — Zero-SDK Build (Built-in Windows Compiler)

No Visual Studio or .NET SDK required on Windows 10 / 11:

```bat
build.bat
```

or via PowerShell:

```powershell
.\build.ps1
```

This compiles `src\*.cs` using the built-in Windows .NET Framework `csc.exe` and outputs `dist\YamahaFlyout.exe`.

### Option 2 — .NET 8 SDK

```powershell
dotnet build YamahaFlyout.csproj -c Release
```

### Regenerating `assets/icon.ico`

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\generate-icon.ps1
```

---

## Privacy & Security

- **100% Local LAN only** — Communicates exclusively with private RFC 1918 LAN IPv4 addresses (`192.168.x.x`, `10.x.x.x`, `172.16.x.x–172.31.x.x`), skipping VPN / virtual adapters during SSDP discovery.
- **Zero telemetry or cloud requests** — Never connects to external servers.
- **Clean configuration storage** — User settings (remembered LAN IP and model name) are saved in `%APPDATA%\YamahaFlyout\config.json`, keeping the repository clean of personal data.
- **Windows SmartScreen** — Unsigned open-source binaries may trigger a SmartScreen warning on first run; you can verify SHA-256 checksums from Releases or compile directly from source with `build.bat`.

---

## Disclaimer & License

This is an independent, unofficial open-source project and is **not** affiliated with, endorsed by, or sponsored by Yamaha Corporation or Microsoft Corporation. *Yamaha*, *MusicCast*, and *Windows* are trademarks of their respective owners and are referenced solely to describe compatibility.

Licensed under the [MIT License](LICENSE).

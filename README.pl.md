# Yamaha Flyout

> [English documentation (README.md)](README.md)

Lekka, natywna aplikacja dla **Windows 11**, wyglądająca jak wbudowany panel szybkich ustawień / głośności systemu Windows, służąca do sterowania **dowolnym głośnikiem sieciowym, amplitunerem AV, soundbarem, streamerem lub telewizorem** sterowanym przez sieć LAN — obsługuje m.in. **Yamaha MusicCast / XML**, **Denon / Marantz** oraz **dowolne urządzenia UPnP / DLNA `MediaRenderer`** (*Sonos, Samsung, LG, Sony, Philips, JBL, Bose, Harman Kardon, WiiM, KEF, Onkyo, Pioneer, Kodi, Volumio*).

Wykorzystuje układ **dwóch oddzielnych, półprzezroczystych kart Acrylic (efekt matowego szkła)** identyczny z natywnym panelem Windows 11 (u góry karta odtwarzacza z okładką albumu 64×64 i pełnymi białymi ikonami `⏮ ▶ ⏭`, na dole karta szybkich ustawień z kafelkami w kolorze akcentu systemu, suwakiem głośności i dolnym paskiem z zębatką) oraz dopasowane półprzezroczyste menu kontekstowe Windows 11. Przypina minimalistyczną **windowsową ikonę głośnika od przodu** na przezroczystym tle bezpośrednio na pasku zadań — **obok strzałki `^`**, a nie pod nią.

---

## Funkcje (bez zbędnych dodatków)

Aplikacja skupia się wyłącznie na najważniejszych funkcjach codziennego sterowania:

- **Włączanie / Czuwanie** — kafelek zasilania w stylu Windows 11 Quick Settings podświetlony kolorem akcentu systemu.
- **Pauzowanie / Wznawianie (hybrydowe Yamaha + Windows SMTC)** — automatycznie wyświetla tytuł, wykonawcę, okładkę `64×64` i steruje odtwarzaniem zarówno z **Yamaha MusicCast** (*Spotify Connect, AirPlay, Bluetooth, TIDAL, USB*), jak i z **platform streamingowych na komputerze** (*Spotify, YouTube / YouTube Music w Operze/Chrome/Edge, Apple Music, TIDAL, SoundCloud, VLC*), gdy amplituner gra przez `HDMI`.
- **Przewijanie** — krótkie kliknięcie `⏮` / `⏭` przełącza utwory, **przytrzymanie** przewija w tył/przód (na platformach Windows co ±5 s), a pasek postępu pozwala przeskakiwać w dowolne miejsce utworu.
- **Zmiana głośności i wyciszanie** — natywny suwak głośności w stylu WinUI 3 (z obsługą rolki myszy i odczytem w dB), kafelek wyciszenia oraz dynamiczna ikona głośnika.
- **Zmiana wejścia (HDMI / konsole / TV / Audio / Bluetooth)** — przycisk w stopce dolnej karty (lub skrót `I`) otwiera półprzezroczyste menu wyboru źródła z nazwami podpiętych urządzeń (*Yamaha MusicCast/XML* i *Denon/Marantz*).

### Integracja z Windows 11

- **Widoczna od razu obok strzałki `^`** — przy pierwszym uruchomieniu automatycznie promuje swoją ikonę w zasobniku Windows 11 bezpośrednio na pasek zadań (nie chowa się pod `^`).
- **Windowsowe logo głośnika od przodu na przezroczystym tle** — ostra, monochromatyczna kolumna głośnikowa w stylu ikon systemowych Windows 11 (automatycznie dostosowuje się do jasnego/ciemnego paska i przyciemnia się w trybie czuwania) oraz przezroczysta ikona aplikacji `.ico`.
- **Ultralight i zero zależności** — czysty natywny C# + Win32 Acrylic (bez WPF, bez DirectX/GPU, bez odpytywania w tle w spoczynku, ~2–3 MB pamięci roboczej w spoczynku i 0,0% CPU). Bez Node.js i bez Electrona.
- **Uniwersalne auto-wykrywanie w sieci (SSDP)** — równolegle odnajduje **wszystkie** sterowalne głośniki, soundbary, amplitunery i TV w sieci LAN z szybkim przełącznikiem urządzeń w menu opcji (`⚙` / PPM):
  - **Yamaha MusicCast (YXC JSON)** oraz starsze **Yamaha HTTP XML**,
  - **Denon / Marantz AVR**,
  - **Uniwersalny UPnP / DLNA `MediaRenderer`** (`RenderingControl` + `AVTransport` — Sonos, Samsung, LG, Sony, WiiM, JBL, Bose, KEF, Onkyo, Pioneer, Kodi, Volumio i inne).

---

## Szybki start

1. Pobierz `YamahaFlyout.exe` z zakładki [Releases](https://github.com/spadamy/YamahaFlyout/releases) lub zbuduj samodzielnie przez `build.bat`.
2. Uruchom **`YamahaFlyout.exe`**.
3. Ikona Yamahy pojawi się automatycznie na pasku zadań obok strzałki `^`.
4. **Lewy klik** otwiera panel sterowania; **prawy klik** otwiera szybkie menu (*Włącz/Czuwanie*, *Wycisz*, *Wykryj w sieci*, *Ustaw IP ręcznie*, *Przypnij obok strzałki*, *Autostart z Windows*, *Zakończ*).

### Skróty (gdy panel jest otwarty)

| Skrót | Działanie |
| --- | --- |
| `Rolka myszy` / `↑` `↓` | Głośność `+1 dB` / `-1 dB` |
| `M` | Wycisz / Odcisz |
| `Spacja` | Odtwórz / Pauza |
| `←` / `→` | Poprzedni / Następny utwór |
| `Przytrzymaj ⏮ / ⏭` | Szybkie cofanie / przewijanie |
| `P` | Włącz / Czuwanie |
| `I` | Otwórz menu zmiany wejścia |
| `Esc` | Zamknij panel |

---

## Kompilacja ze źródeł

Nie wymaga instalacji Visual Studio ani .NET SDK — wystarczy wbudowany w Windows kompilator C#:

```bat
build.bat
```

Gotowy plik powstanie w `dist\YamahaFlyout.exe`. Możesz też użyć `.NET 8 SDK`:

```powershell
dotnet build YamahaFlyout.csproj -c Release
```

---

## Prywatność i bezpieczeństwo

- Aplikacja działa **wyłącznie w lokalnej sieci LAN** (tylko prywatne adresy IPv4 RFC 1918, bez telemetrii i bez połączeń z internetem).
- Konfiguracja zapisywana jest w `%APPDATA%\YamahaFlyout\config.json` (poza folderem repozytorium).

## Licencja i zastrzeżenia

Projekt jest niezależnym oprogramowaniem open-source i **nie jest** powiązany z firmą Yamaha Corporation ani Microsoft Corporation. Udostępniany na licencji [MIT](LICENSE).

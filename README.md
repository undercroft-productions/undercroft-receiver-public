# Undercroft Receiver

> **New in 1.2:** Listen through UberSDR, tune your own SDRplay over the network, or explore remote FM radio. Audio-only receivers get a pulsing blue antenna instead of a blank waterfall.

![Undercroft Receiver: black glass, blue RF meter, and red On Air lamp](docs/media/faceplate.svg)

**A shortwave listening desk for Windows. No antenna or radio hardware required.**

Undercroft Receiver connects to a software-defined radio over the network. Pick a receiver, turn the dial, and listen to what its antenna is actually hearing. The faceplate borrows from classic hi-fi: black glass, backlit legends, a blue analog RF meter, and a red **ON AIR** lamp.

[**Windows download**](#windows-download) · [Build from source](#build-from-source) ·
[Quick start](#quick-start) · [Features](#features) · [Screenshots](#screenshots)

## Windows download

> [!IMPORTANT]
> **Requires Microsoft .NET 10 Desktop Runtime (Windows x64).** [Install it from Microsoft](https://dotnet.microsoft.com/en-us/download/dotnet/10.0): choose **Desktop Runtime → Windows → x64**. **Do not choose x86 (32-bit) or Arm64.** The installer filename should start with `windowsdesktop-runtime-10.0.` and end with `-win-x64.exe`. The plain .NET Runtime is not enough, and the Undercroft ZIP does not include the runtime.

[Download 1.2 for Windows x64](https://github.com/undercroft-productions/undercroft-receiver-public/releases/download/v1.2.0/Undercroft-Receiver-1.2-Windows-x64.zip) · [Release notes and SHA-256 checksum](https://github.com/undercroft-productions/undercroft-receiver-public/releases/tag/v1.2.0). It contains an unsigned `Undercroft Receiver.exe` launcher, the app DLLs, and the license and privacy notices.

## Quick start

1. **Install the .NET 10 Desktop Runtime (Windows x64)** if it is not already installed. Then extract the whole ZIP and launch `Undercroft Receiver.exe`. Keep the other extracted files with it.
2. **Choose a receiver.** Start with a built-in KiwiSDR under **Receivers → Starter**, then select **Start receiver**. If it’s busy, try another receiver. **Refresh** pulls the public directory.
3. **Find something to hear.** Double-click a station in **Presets**, or press **Ctrl+L** and enter a frequency such as `9395 kHz`. Try **On Air** for scheduled broadcasts and alternate receiver suggestions. A schedule or preset is a place to look, not a guarantee you’ll hear the station.

**Already listening?** Press **Ctrl+R** to start or stop a WAV aircheck, or open **Logbook** to make a quick note. **Ctrl+Enter** starts or stops the selected connection.

## If the app won’t open

Run the **x64** host explicitly in PowerShell:

```powershell
& "$env:ProgramFiles\dotnet\dotnet.exe" --list-runtimes
```

Look for `Microsoft.WindowsDesktop.App 10.0.x` under `C:\Program Files\dotnet`. If the launch error lists .NET 10 under **other architectures → x86**, or the runtime is only under `C:\Program Files (x86)\dotnet`, install the **Windows x64 Desktop Runtime** above. Both versions can be installed together. Then reopen the same Undercroft EXE; no need to download it again.

If the Desktop Runtime is present and the launcher still reports a startup error, open PowerShell in the extracted folder and run the app directly to see the error:

```powershell
& "$env:ProgramFiles\dotnet\dotnet.exe" '.\Undercroft Receiver.dll'
```

## Features

### New receivers in 1.2

| Want to listen to… | Where to start |
| --- | --- |
| **Shortwave on UberSDR** | Go to **Receivers → Refresh**, choose **All**, and filter by **UberSDR**. Select a receiver, click **Listen**, and tune a frequency such as `9395 kHz` in **AM**. |
| **A scheduled broadcast** | In **On Air**, select a listing and click **Find clearest**. It samples up to three eligible public UberSDRs. Signal strength relative to noise tells you where to try, not what station is on the frequency. |
| **Your own SDRplay** | Enable the WebSocket Server in SDRconnect, then choose **Receivers → Starter → My Shack · SDRconnect**. For another computer on your network, add its address under **Add… → SDRconnect**. |
| **Remote broadcast FM** | Go to **Receivers → Refresh**, filter by **FM-DX**, and try a tunable receiver. Enter a frequency such as `99.5 MHz`. Station text appears when the receiver supplies RDS. |

The **LIVE AUDIO** antenna pulses with incoming audio on UberSDR, FM-DX, and other audio-only connections. It is not an RF strength meter. Receivers that provide spectrum still show the real waterfall. See the [receiver setup guide](docs/RECEIVERS.md) for details.

### At the listening desk

| At the desk | What it does |
| --- | --- |
| **Tune** | Live spectrum and waterfall where the server provides them, an animated RF meter, A/B tuning, mode and bandwidth control, and zoom. |
| **Find a signal** | 50 starter receivers, a searchable public directory and map, receiver favorites, and regional suggestions from On Air. Program titles appear when a broadcaster’s guide has a matching slot. |
| **Build a listening rotation** | 116 starter presets across 14 banks. Save favorites, scan a bank, or save an entire listening setup and recall the receiver, frequency, mode, and bandwidth together. |
| **Keep the catch** | Record WAV airchecks, play them back, keep a station log, and export the log as CSV. Backup and restore can include recorded airchecks. |
| **Decode pictures** | The Image Desk decodes manual weatherfax and SSTV from receiver audio or a supported WAV file, then saves a PNG. SSTV supports Robot 36, Martin M1, and PD120. |
| **Make it yours** | Optional local weather by ZIP or city, Fahrenheit/Celsius, and an always-on-top setting. Weather starts disabled. |

## Screenshots

![Undercroft Receiver 1.0 connected to a test receiver, with the blue RF meter, live waterfall, and receiver library](docs/media/receiver-console.png)

*The listening desk, connected to a local test receiver. The signal and waterfall shown are test data.*

| On Air | Image Desk |
| --- | --- |
| [![Broadcast schedule and receiver recommendation](docs/media/on-air.png)](docs/media/on-air.png) | [![The Image Desk controls for weatherfax and SSTV](docs/media/image-desk.png)](docs/media/image-desk.png) |

[Weather and the faceplate](docs/media/weather.png) · [Settings dialog](docs/media/settings.png). All screenshots were captured from the Windows 1.0 build.

## Receiver compatibility

- **KiwiSDR:** Native tuning, audio, and waterfall where available. Scanning can dwell on stronger signals.
- **OpenWebRX:** Experimental native support. Coverage depends on the server’s active profile; scans step through eligible frequencies on a timer.
- **Classic WebSDR:** Opens the selected receiver in your browser.
- **UberSDR:** Native audio and tuning. On Air can compare the signal-to-noise of a few public receivers. No native waterfall.
- **My Shack (SDRconnect):** Tune, listen, and view the spectrum of an RSP served by SDRconnect over its WebSocket API.
- **FM-DX:** Public FM audio and RDS when supplied. Some receivers limit tuning.
- **Not supported:** Direct USB hardware control, native classic WebSDR audio, SpyServer, and transmitting. There is no Mac, Linux, or hosted browser edition.

## Field guides

- [UberSDR, Find clearest, SDRconnect, and FM-DX](docs/RECEIVERS.md)

- [Preset banks and scanning](docs/PRESETS.md)
- [Saved listening setups](docs/LISTENING-SETUPS.md)
- [Settings, weather, and data providers](docs/SETTINGS.md)
- [Backup and restore](docs/BACKUP.md)
- [Weatherfax and SSTV instructions](docs/IMAGE-DESK.md)

The app needs no Undercroft account. Logbook, favorites, recordings, and preferences stay on your computer. Connecting makes a request to the chosen receiver. Directory and schedule refresh are opt-in on fresh profiles, and weather is off until enabled. See [Privacy and network connections](docs/PRIVACY.md).

## Build from source

On Windows with the **.NET 10 SDK**, run from the repository root:

```powershell
dotnet run --project tests/ReceiverSmoke.csproj -c Release
dotnet build src/Undercroft.csproj -c Release
# Optional: reproduce the downloadable ZIP (also needs Visual Studio C++ Build Tools).
./tools/Package-Windows.ps1
```

A normal SDK build places the app under `src/bin/Release`. The packaging script creates the Windows ZIP and checksum under `dist`. The Windows CI recipe in `docs/windows-ci.example.yml` exercises that executable against local KiwiSDR and OpenWebRX fixtures, including a busy receiver, tuning, WAV recording, and screen layout. No public receiver slots are used for those tests.

## License & credits

[MIT](LICENSE). Receiver code was adapted from [KiwiDX](https://github.com/noakmilo/KiwiDX) with its [original license](THIRD-PARTY-KIWIDX.txt) preserved. Audio uses [NAudio](https://github.com/naudio/NAudio), and UberSDR decompression uses [ZstdSharp](https://github.com/oleg-st/ZstdSharp). Directory and schedule data come from [Receiverbook](https://www.receiverbook.de/map), [EiBi](https://www.eibispace.de/), [HFCC](https://new.hfcc.org/data/), [WRMI](https://wrmi.net/schedule/), and [WBCQ](https://www.wbcq.com/schedule/); these datasets are not bundled. Optional weather uses [Open-Meteo](https://open-meteo.com/), subject to its free noncommercial endpoint terms. See the full [third-party notices and provider notes](docs/THIRD-PARTY.md).

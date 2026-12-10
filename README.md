# Undercroft Receiver

> **New in 2.0.5:** [Signal Desk](docs/SIGNAL-DESK.md) docks the radio tools beside the waterfall. Tuck it away for full-width listening, or open the [CW Desk](docs/CW-DESK.md) to decode Morse and practice by ear. The Windows release also refines On Air, the Logbook, receiver status and selector rendering.

![Undercroft Receiver: black glass, blue RF meter, and red On Air lamp](docs/media/faceplate.svg)

**A shortwave listening desk for Windows, Apple Silicon Mac (beta), and Linux (beta). No antenna or radio hardware required.**

Undercroft Receiver connects to a software-defined radio over the network. Pick a receiver, turn the dial, and listen to what its antenna is actually hearing. The faceplate borrows from classic hi-fi: black glass, backlit legends, a blue analog RF meter, and a red **ON AIR** lamp.

[**Windows download**](#windows-download) · [**Mac beta download**](#mac-beta-download) · [**Linux beta downloads**](#linux-beta-downloads) · [Build from source](#build-from-source) ·
[Quick start](#quick-start) · [What to listen to](#what-to-listen-to) · [Features](#features) · [Screenshots](#screenshots)

## Windows download

> [!IMPORTANT]
> **Requires Microsoft .NET 10 Desktop Runtime (Windows x64).** [Install it from Microsoft](https://dotnet.microsoft.com/en-us/download/dotnet/10.0): choose **Desktop Runtime → Windows → x64**. **Do not choose x86 (32-bit) or Arm64.** The installer filename should start with `windowsdesktop-runtime-10.0.` and end with `-win-x64.exe`. The plain .NET Runtime is not enough, and the Undercroft ZIP does not include the runtime.

[Download 2.0.5 for Windows x64](https://github.com/undercroft-productions/undercroft-receiver-public/releases/download/v2.0.5/Undercroft-Receiver-2.0.5-Windows-x64.zip) · [Release notes and SHA-256 checksum](https://github.com/undercroft-productions/undercroft-receiver-public/releases/tag/v2.0.5). It contains an unsigned `Undercroft Receiver.exe` launcher, the app DLLs, and the license and privacy notices.

## Mac beta download

[**Download Mac Beta 5 (Apple Silicon)**](https://github.com/undercroft-productions/undercroft-receiver-public/releases/download/v2.0.5-mac.beta.5/Undercroft-Receiver-Mac-Beta-5-arm64.zip) · [Installation, checksum, and release notes](https://github.com/undercroft-productions/undercroft-receiver-public/releases/tag/v2.0.5-mac.beta.5)

Requires an **Apple Silicon Mac running macOS 27 or later**. No separate .NET installation needed. Unzip the download and open **Undercroft Receiver.app** from Finder. This prerelease isn't notarized; the release notes explain how to verify it and open the app without turning off Gatekeeper.

Mac Beta 5 adds the retractable Library, CW and Fax/SSTV desks, presets and favorites, On Air, WAV airchecks, Logbook, and optional weather. [See the shared desktop features and limits](https://github.com/undercroft-productions/undercroft-receiver-public/blob/v2.0.5-mac.beta.5/docs/DESKTOP-PARITY.md).

## Linux beta downloads

| Distribution family | x86-64 download |
| --- | --- |
| Debian / Ubuntu | [.deb](https://github.com/undercroft-productions/undercroft-receiver-public/releases/download/v2.0.5-linux.beta.4/undercroft-receiver-2.0.5-beta4-amd64.deb) |
| Fedora / RHEL-compatible | [.rpm](https://github.com/undercroft-productions/undercroft-receiver-public/releases/download/v2.0.5-linux.beta.4/undercroft-receiver-2.0.5-0.1.beta4.x86_64.rpm) |
| Arch / CachyOS | [.pkg.tar.zst](https://github.com/undercroft-productions/undercroft-receiver-public/releases/download/v2.0.5-linux.beta.4/undercroft-receiver-2.0.5.beta4-1-x86_64.pkg.tar.zst) |

[Installation, checksums, and test status](https://github.com/undercroft-productions/undercroft-receiver-public/releases/tag/v2.0.5-linux.beta.4). No separate .NET install is needed. The Linux packages share the Mac beta’s [interface and features](https://github.com/undercroft-productions/undercroft-receiver-public/blob/v2.0.5-linux.beta.4/docs/DESKTOP-PARITY.md). See the release notes for platform-specific test results.

## Quick start

*These steps are for Windows. For Mac or Linux, see the [Mac beta instructions](#mac-beta-download) or [Linux packages](#linux-beta-downloads).*

1. **Install the .NET 10 Desktop Runtime (Windows x64)** if it is not already installed. Then extract the whole ZIP and launch `Undercroft Receiver.exe`. Keep the other extracted files with it.
2. **Choose a receiver.** Start with a built-in KiwiSDR under **Receivers → Starter**, then select **Start receiver**. If it’s busy, try another receiver. **Refresh** pulls the public directory.
3. **Find something to hear.** Double-click a station in **Presets**, or press **Ctrl+L** and enter a frequency such as `9395 kHz`. Try **On Air** for scheduled broadcasts and alternate receiver suggestions. A schedule or preset is a place to look, not a guarantee you’ll hear the station.

**Already listening?** Press **Ctrl+R** to start or stop a WAV aircheck, or open **Logbook** to make a quick note. **Ctrl+Enter** starts or stops the selected connection.

## What to listen to

### Tune your first station

1. In **Receivers**, select an HF receiver and click **Listen**. For eastern North America, try **Westminster Sky Loop** (KiwiSDR) or refresh the list and try **NA5B** (UberSDR). If one is busy or noisy, try another receiver in the region.
2. Press **Ctrl+L** to focus the dial. For WRMI, enter `9395 kHz`, select **AM**, then click **Tune** or press **Enter**. You can also enter `9.395 MHz`; use an explicit unit if you're unsure. Leave bandwidth on **Auto** to start.
3. For a scheduled show, try **On Air → Update** and search by frequency or broadcaster. Select the listing and try **Find clearest** on compatible UberSDRs, or tune directly if the show isn't named in the list. On audio-only receivers, the blue **LIVE AUDIO** antenna replaces the waterfall.

### Starter frequencies

| Tune (kHz) | Mode | What to listen for |
| --- | --- | --- |
| **10000**, **5000**, **15000** | AM | [NIST WWV](https://www.nist.gov/pml/time-and-frequency-division/time-distribution/radio-station-wwv) time ticks and a voice minute marker. Try **10000** first, **5000** after dark, and **15000** in daylight. WWVH in Hawaii shares these frequencies, so listen for the station ID. |
| **9395** | AM | [WRMI](https://wrmi.net/schedule/) from Florida, aimed at North America. Start here for music and radio hobby shows in the evening. |
| **5950** | AM | [WRMI](https://wrmi.net/schedule/), a lower-frequency evening option for North America. The programming isn't necessarily the same as on 9395. |
| **7490** | AM | [WBCQ The Planet](https://www.wbcq.com/schedule/) from Maine. Try a northeastern U.S. receiver around showtime. |
| **9955** | AM | [WRMI](https://wrmi.net/schedule/) aimed toward Latin America. If it fades on a northeastern receiver, try one in the southeastern U.S. or Caribbean. WRMI also streams this channel on its website. |
| **15770** | AM | [WRMI](https://wrmi.net/schedule/) aimed toward Europe. Try it during daylight or compare with a European receiver. |

### A few shows worth catching

**North American winter schedule (B26), checked December 9, 2026.** These are selected published slots, not a live guarantee. The app's clock is in **UTC**. In U.S. winter, **EST = UTC−5**, so a late evening show can appear under **the next day** in UTC. Recheck the source after a clock change or seasonal schedule change.

| Show | U.S. Eastern (EST) | Start (UTC) | Tune (AM) |
| --- | --- | --- | --- |
| [Blues Radio International](https://wrmi.net/programs/blues-radio-international/) · live blues and interviews | Tuesday 8:00 p.m. | Wednesday 01:00 | **9395 kHz** · WRMI |
| [CQ Calling](https://wrmi.net/programs/cq-calling/) · ham radio and shortwave listening | Thursday 7:30 p.m. | Friday 00:30 | **9395 kHz** · WRMI |
| [Early Jazz Radio Broadcast International](https://wrmi.net/programs/early-jazz-radio-broadcast/) · ragtime through big-band swing | Thursday 11:00 p.m. | Friday 04:00 | **5950 kHz** · WRMI |
| [Early Jazz Radio Broadcast International](https://wrmi.net/programs/early-jazz-radio-broadcast/) · another airing | Friday 9:00 p.m. | Saturday 02:00 | **9395 kHz** · WRMI |
| [Marion’s Attic](https://www.wbcq.com/schedule/index.php?fn=p&id=27) · early records and cylinders | Sunday 5:00 p.m. | Sunday 22:00 | **7490 kHz** · WBCQ |
| [Tom Call Theater](https://www.wbcq.com/schedule/index.php?fn=p&id=330) · the slot after Marion’s Attic | Sunday 6:00 p.m. | Sunday 23:00 | **7490 kHz** · WBCQ |
| [Blues Radio International](https://wrmi.net/programs/blues-radio-international/) · another airing | Sunday 9:00 p.m. | Monday 02:00 | **9955 kHz** · WRMI |

If a show is missing, check the [WRMI transmitter schedule](https://wrmi.net/schedule/) or [WBCQ program guide](https://www.wbcq.com/schedule/), confirm the UTC day and mode, and try a different receiver. Hearing a carrier doesn't confirm which show is playing.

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
| **Build a listening rotation** | 119 starter presets across 14 banks. Save favorites, scan a bank, or save an entire listening setup and recall the receiver, frequency, mode, and bandwidth together. |
| **Keep the catch** | Record WAV airchecks, play them back, keep a station log, and export the log as CSV. Backup and restore can include recorded airchecks. |
| **Copy Morse** | Receive and decode CW, replay a WAV, or listen to a generated practice message with the answer hidden. |
| **Decode pictures** | The Image Desk decodes manual weatherfax and SSTV from receiver audio or a supported WAV file, then saves a PNG. SSTV supports Robot 36, Martin M1, and PD120. |
| **Make it yours** | Optional local weather by ZIP or city, Fahrenheit/Celsius, and an always-on-top setting. Weather starts disabled. |

## Screenshots

![Undercroft Receiver 1.0 connected to a test receiver, with the blue RF meter, live waterfall, and receiver library](docs/media/receiver-console.png)

*The listening desk, connected to a local test receiver. The signal and waterfall shown are test data.*

| On Air | Image Desk |
| --- | --- |
| [![Broadcast schedule and receiver recommendation](docs/media/on-air.png)](docs/media/on-air.png) | [![The Image Desk controls for weatherfax and SSTV](docs/media/image-desk.png)](docs/media/image-desk.png) |

[Weather and the faceplate](docs/media/weather.png) · [Settings dialog](docs/media/settings.png). All screenshots were captured from the Windows 1.0 build.

## Report a bug

[Open a GitHub issue](https://github.com/undercroft-productions/undercroft-receiver-public/issues/new). Include the app version, OS and display scaling, what you did, what you expected, and what happened. For a receiver issue, include its public name, frequency, and mode. Please leave out passwords, private receiver addresses, and location details.

## Receiver compatibility

- **KiwiSDR:** Native tuning, audio, and waterfall where available. Scanning can dwell on stronger signals.
- **OpenWebRX:** Experimental native support. Coverage depends on the server’s active profile; scans step through eligible frequencies on a timer.
- **Classic WebSDR:** Opens the selected receiver in your browser.
- **UberSDR:** Native audio and tuning. On Air can compare the signal-to-noise of a few public receivers. No native waterfall.
- **My Shack (SDRconnect):** Tune, listen, and view the spectrum of an RSP served by SDRconnect over its WebSocket API.
- **FM-DX:** Public FM audio and RDS when supplied. Some receivers limit tuning.
- **Not supported:** Direct USB hardware control, native classic WebSDR audio, SpyServer, and transmitting. The [Mac](#mac-beta-download) and [Linux](#linux-beta-downloads) betas support fewer receiver types and features. There is no hosted browser edition.

## Field guides

- [UberSDR, Find clearest, SDRconnect, and FM-DX](docs/RECEIVERS.md)

- [Preset banks and scanning](docs/PRESETS.md)
- [Saved listening setups](docs/LISTENING-SETUPS.md)
- [Settings, weather, and data providers](docs/SETTINGS.md)
- [Backup and restore](docs/BACKUP.md)
- [Signal Desk and full-width listening](docs/SIGNAL-DESK.md)
- [CW Desk: live Morse, WAV replay, and practice](docs/CW-DESK.md)
- [Weatherfax and SSTV instructions](docs/IMAGE-DESK.md)

The app needs no Undercroft account. Logbook, favorites, recordings, and preferences stay on your computer. Connecting makes a request to the chosen receiver. Directory and schedule refresh are opt-in on fresh profiles, and weather is off until enabled. See [Privacy and network connections](docs/PRIVACY.md).

## Build from source

On Windows with the **.NET 10 SDK**, run from the repository root:

```powershell
dotnet run --project tests/ReceiverSmoke.csproj -c Release
dotnet build src/Undercroft.csproj -c Release
# Optional: reproduce the downloadable ZIP (requires Python 3 and Git).
./tools/Package-Windows.ps1
```

A normal SDK build places the app under `src/bin/Release`. The packaging script creates the Windows ZIP and checksum under `dist`. The Windows CI recipe in `docs/windows-ci.example.yml` exercises that executable against local KiwiSDR and OpenWebRX fixtures, including a busy receiver, tuning, WAV recording, and screen layout. No public receiver slots are used for those tests.

The beta releases also link to their exact tagged source: [Mac Beta 5](https://github.com/undercroft-productions/undercroft-receiver-public/blob/v2.0.5-mac.beta.5/mac/README.md) and [Linux Beta 4](https://github.com/undercroft-productions/undercroft-receiver-public/blob/v2.0.5-linux.beta.4/linux/README.md).

## License & credits

[MIT](LICENSE). Receiver code was adapted from [KiwiDX](https://github.com/noakmilo/KiwiDX) with its [original license](THIRD-PARTY-KIWIDX.txt) preserved. Audio uses [NAudio](https://github.com/naudio/NAudio), and UberSDR decompression uses [ZstdSharp](https://github.com/oleg-st/ZstdSharp). Directory and schedule data come from [Receiverbook](https://www.receiverbook.de/map), [EiBi](https://www.eibispace.de/), [HFCC](https://new.hfcc.org/data/), [WRMI](https://wrmi.net/schedule/), and [WBCQ](https://www.wbcq.com/schedule/); these datasets are not bundled. Optional weather uses [Open-Meteo](https://open-meteo.com/), subject to its free noncommercial endpoint terms. See the full [third-party notices and provider notes](docs/THIRD-PARTY.md).

# Receiver preview 1.1

Test this alongside v1.0, not over it. Extract the entire Windows x64 ZIP into a new folder and open **Undercroft Receiver.exe**. It still requires the [Microsoft .NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The plain, x86, and Arm64 runtime installers do not satisfy that requirement. The executable is unsigned; keep its DLLs with it.

The preview uses separate settings, favorites, recordings, and logbook folders. If you want to bring over your 1.0 settings, export a backup from 1.0 and restore it in the preview, not the other way around. The existing v1.0 download and your installation are unaffected.

| To test | Start here |
| --- | --- |
| **UberSDR / Find clearest** | In **On Air → Update**, select an active broadcast and click **Find clearest**. Undercroft compares passband signal-to-noise on a few public UberSDRs and tries the best one if it clears the minimum threshold. A strong signal does not confirm the scheduled station's identity. You can also choose an UberSDR directly from **Receivers → Refresh**. The UberSDR preview supplies audio, not a waterfall. |
| **My Shack** | Connect the RSP1B and in SDRconnect, open **Primary SP ··· → Preferences** and enable **WebSocket Server** (default port 5454). On the same PC, select **Receivers → Starter → My Shack · SDRconnect**. To connect to another machine or port, use **Add… → SDRconnect** with its WebSocket address. Keep the endpoint on your own network. Try a known station, then change bands. |
| **FM-DX** | Choose **Receivers → Refresh**, filter to **FM-DX**, then select a tunable receiver. Tune a broadcast FM frequency such as **99.5 MHz**. When available, the station's RDS text appears in the status bar. FM-DX does not supply a waterfall. |

Hosts may be busy, restrict control, or stop the connection. Try another receiver rather than assuming the broadcast went off-air. Preset scanning remains limited to the original native receivers. The new public directories refresh on request. **Find clearest** contacts the UberSDR directory and opens short receive-only comparison sessions; it does not probe manually entered receivers. Private SDRconnect addresses stay in your preview profile.

When reporting a problem, note the receiver name, frequency, UTC time, and any status shown.

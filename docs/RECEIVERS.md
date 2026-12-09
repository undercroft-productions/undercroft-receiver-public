# Receiver setup

Close Undercroft before switching versions. Keep the 1.0 program folder if you want an easy rollback. Extract the entire Windows x64 ZIP into a new folder and open **Undercroft Receiver.exe**. It still requires the [Microsoft .NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The plain, x86, and Arm64 runtime installers do not satisfy that requirement. The executable is unsigned; keep its DLLs with it.

The 1.2 release uses your existing 1.0 settings, favorites, recordings, and logbook. If you added anything in the separately installed 1.1 preview, export a backup from that preview first. Restoring a backup replaces settings and logbook data rather than merging them.

| Receiver or feature | Start here |
| --- | --- |
| **UberSDR / Find clearest** | In **On Air → Update**, select an active broadcast and click **Find clearest**. Undercroft compares passband signal-to-noise on a few public UberSDRs and tries the best one if it clears the minimum threshold. A strong signal does not confirm the scheduled station's identity. To connect directly, go to **Receivers → Refresh**, choose **All**, filter by **UberSDR**, select a receiver, and click **Listen**. The extra directory is loaded on refresh; clear the search box if the result list is empty. UberSDR supplies audio, not a waterfall. |
| **My Shack** | Connect the RSP1B and in SDRconnect, open **Primary SP ··· → Preferences** and enable **WebSocket Server** (default port 5454). On the same PC, select **Receivers → Starter → My Shack · SDRconnect**. To connect to another machine or port, use **Add… → SDRconnect** with its WebSocket address. Keep the endpoint on your own network. Try a known station, then change bands. |
| **FM-DX** | Choose **Receivers → Refresh**, filter to **FM-DX**, then select a tunable receiver. Tune a broadcast FM frequency such as **99.5 MHz**. When available, the station's RDS text appears in the status bar. FM-DX does not supply a waterfall. |

On audio-only connections, a blue antenna replaces the waterfall and responds to incoming audio. It is not an RF strength meter. The graphic stays still when Windows animations are disabled.

Hosts may be busy, restrict control, or stop the connection. Try another receiver rather than assuming the broadcast went off-air. Preset scanning remains limited to the original native receivers. The new public directories refresh on request. **Find clearest** contacts the UberSDR directory and opens short receive-only comparison sessions; it does not probe manually entered receivers. Private SDRconnect addresses stay in your local profile.

When reporting a problem, note the receiver name, frequency, UTC time, and any status shown.

# Privacy and network connections

Undercroft Receiver has no app account, telemetry, or advertising. It is a desktop client, not a hosted radio service. The ON AIR lamp is decorative; the app does not transmit.

| When you do this | Where the request goes |
| --- | --- |
| Start a receiver | Directly to the receiver host you chose. The operator or its network can see your IP address and receiver requests, such as tuning commands. Classic WebSDR opens in your browser. Some receivers use unencrypted HTTP/WebSocket; never put passwords or confidential data in a receiver URL. |
| Refresh Receivers or update On Air | The directory, schedule and broadcaster endpoints named in [the service notes](THIRD-PARTY.md). Manual refresh remains available with automatic refresh off. Automatic refresh is off on a fresh profile and can be enabled under **Settings → Data sources**. Existing saved choices are kept. |
| Find a weather location | A ZIP goes to Zippopotam.us or a city search goes to Open-Meteo’s geocoder, as appropriate. It does not request device or IP-based geolocation. |
| Apply and enable local weather | Open-Meteo receives the selected location rounded to two decimal places at launch and during refresh. Weather is off on a fresh profile and can be disabled and cleared in Settings. |

Station favorites, the logbook, cached listings, weather preferences, and listening setups are stored under `%LOCALAPPDATA%\Undercroft Receiver`. WAV airchecks default to your Documents folder under `Undercroft Receiver\Airchecks`. Backup ZIPs and logbook CSVs may contain your notes, receiver addresses, and optionally audio. Review them before sharing. The app does not upload them; third-party backup/sync for your Windows folders is outside the app’s control.

**Nearest Baltimore** uses a fixed reference point in the software, not your location. The app provides tools to listen; it does not guarantee receiver availability, signal identity, or whether a transmission may be recorded or redistributed in your jurisdiction.

### Additional receivers in 1.1

Manually refreshing Receivers also asks the UberSDR and FM-DX directories for public receiver metadata. **Find clearest** opens a short receive-only session with up to three eligible public UberSDR tunnels to compare signal-to-noise; those hosts see your IP address, frequency, and modulation. Direct listening, whether on a public receiver or your own SDRconnect server, connects to the selected host. Your local SDRconnect address is not sent to either public directory.

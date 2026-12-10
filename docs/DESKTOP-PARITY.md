# Undercroft Receiver 2.0.5: Mac and Linux betas

The same Avalonia tuner powers the Apple Silicon Mac and Linux x86-64 betas. They are receive-only. They are not the Windows binary or an installer for radio hardware.

## Start listening

1. Choose a KiwiSDR from the receiver picker, or open **Library → Receivers** for the searchable list. Select **Start receiver**, then try **9395 kHz AM** or a preset.
2. Press **Library**, **CW Desk**, or **Fax / SSTV** in the monitor strip to choose a side panel. Press its lit button again for the full-width scope. The selected frequency and audio stay in place.
3. **Library → On Air → Update** fetches the published EiBi schedule and an available HFCC reference for receiver suggestions. Listings are not proof that a program can be heard; compare receivers or listen for a station ID.
4. Use **Record WAV** while connected for a local Aircheck. **Logbook** recalls note-only catches or opens recordings in the system audio player. It does not change the dial when opening a WAV.

## Receivers and decoders

- **KiwiSDR:** tuning, audio, RF level and waterfall when supplied.
- **UberSDR:** native audio and tuning. The audio beacon indicates incoming audio rather than RF strength. No native waterfall.
- **OpenWebRX:** experimental native support with receiver-reported profiles. Tuning can be constrained to the active profile.
- **SDRconnect:** experimental native listening and tuning to a user-entered network WebSocket endpoint. This is not direct USB control of an SDRplay receiver.
- **Classic WebSDR:** browser handoff rather than native audio.
- **CW Desk:** decode supported live audio, open a local PCM WAV, or listen to generated practice and reveal the answer when ready. Local audible replay requires stopping the live receiver first to avoid competing audio outputs.
- **Fax / SSTV:** decode live audio or a local PCM WAV and save PNG. SSTV automatically supports Robot 36, Martin M1 and PD120.

The betas do not include **FM-DX**, **Find clearest**, broadcaster-level WRMI/WBCQ program enrichment, the Windows receiver map, or the full Windows listening setups/export/backup workflow. No application account, transmitting, or teaching/game mode is required or included.

## Local data and optional services

The receiver address you choose is contacted when you connect. **Refresh** for the receiver list and **Update** for On Air contact the listed public directory or schedule services. Optional weather is off initially and uses only the city or ZIP entered and a rounded forecast location. Settings, favorites, logbook and Airchecks stay in the local profile: `~/Library/Application Support/Undercroft Receiver` on Mac and `$XDG_CONFIG_HOME/undercroft-receiver` (or `~/.config/undercroft-receiver`) on Linux. Do not share private receiver URLs or local recordings in public issues.

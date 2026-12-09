# Receiver 0.13: focused code review

## Addressed

- **Feed reliability:** the Receiverbook parser skips incomplete receiver entries rather than interrupting directory loading. A usable receiver can load even when coordinates are missing or not numeric.
- **Network resource limits:** the optional Kiwi public status read has a 64 KiB cap and a ten-second deadline. Connections skip the request when nothing consumes the result.
- **Audio and display:** OpenWebRX ADPCM no longer allocates a temporary array per input byte. The waterfall keeps its display history in a circular bitmap: each frame writes one row rather than shifting and uploading all 250 rows.
- **Local playback boundary:** the logbook only hands the Windows player .wav files directly inside the app's Airchecks folder. It rejects links, other file types, and paths outside the folder.

## Follow-ups

- The upstream EiBi schedule feed uses HTTP. Treat it as unverified schedule information, not confirmation that a station is audible. Confirm a working authenticated endpoint or a different source before changing feed behavior.
- Several public receivers also use HTTP. Use HTTPS where the receiver offers it; do not embed credentials in public receiver URLs.
- Debounce settings writes from frequently moved controls and flush on close. Profile desktop CPU and allocations before assigning numerical savings to the rendering changes.

This was a focused source review, not a penetration test or a comprehensive security audit.

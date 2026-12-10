# Undercroft Receiver for Mac · 2.0.5 Beta 5

This is an Apple Silicon listening build for macOS 27 or later, not a replacement for the stable Windows release. It uses the shared Undercroft C# receiver protocol code, an Avalonia faceplate, and Core Audio playback.

## Download and install

1. [Download the Apple Silicon Beta 5 ZIP](https://github.com/undercroft-productions/undercroft-receiver-public/releases/tag/v2.0.5-mac.beta.5) from the release assets.
2. Extract the ZIP. Open **Undercroft Receiver.app** from the extracted folder, or move it to **Applications**. No .NET installation is needed. Intel Macs aren't supported.
3. This beta is not Developer ID signed or notarized. If macOS blocks it, verify the ZIP against the attached SHA-256 asset first. For a file you expected and verified, see Apple's [per-app opening instructions](https://support.apple.com/en-us/102445). Don't disable Gatekeeper.

## What changed

The shared desktop faceplate keeps the tuner and input controls aligned. Long receiver details scroll; hover or Tab to the strip to pause. Clear **Scroll details** to keep it still. Receiver, schedule and signal status are distinct: a listing is not a verified reception.

The optional **Weather** control is off by default. Enter a US ZIP code or city only if you want a local reading. Place searches use Open-Meteo or Zippopotam.us; forecasts use rounded coordinates and do not request device location.

Report bugs in [GitHub Issues](https://github.com/undercroft-productions/undercroft-receiver-public/issues). Include the macOS version, receiver type, steps, and what you saw or heard. Do not include private receiver URLs or passwords.

## Tune and test

- Start a **KiwiSDR** such as **Westminster · Sky Loop**, then tune **9395 kHz AM**. If the station is quiet, try **WWV at 10000 kHz AM** (or **5000 kHz AM** after dark). If the receiver is full, try another.
- Listen for a minute, then retune, stop, and reconnect. Verify audio and the waterfall independently. For manual UberSDR, supply the receiver's base URL and select **UberSDR**; the live-audio antenna replaces the waterfall.
- Report chip, macOS version, receiver, frequency/mode, and the exact error or symptom. Live Mac launch and Core Audio have not yet been verified.

See the release notes for the supported receiver types and feature differences from Windows. This is a receive-only listening application and does not control a radio plugged into the Mac by USB.

## Build from source

Run `./tools/package-macos.sh` with the .NET 10 SDK, Bash, zip, and shasum. A Mac rebuild uses macOS ad-hoc signing, not Developer ID. The Linux smoke tests are `dotnet run --project mac-smoke/MacUiSmoke.csproj -c Release` and `dotnet run --project tests/ReceiverSmoke.csproj -c Release`.

[Report a bug](https://github.com/undercroft-productions/undercroft-receiver-public/issues/new) with the version, operating system, exact error, and steps. Please omit credentials and private receiver addresses.

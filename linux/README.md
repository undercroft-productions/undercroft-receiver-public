# Undercroft Receiver · Linux · 2.0.5 Beta 4

This is the Linux beta of the same shared desktop listening console as the Mac build. It remembers your receiver and tuning. See the release notes for supported receiver types and platform differences. It is receive-only and does not control a local USB radio.

## Install

Use the package for your **x86-64** desktop. No separate .NET install is needed. Use X11 or a normal Wayland desktop with XWayland available. OpenAL Soft uses your desktop's default sound output.

| Family | Package | Command from your download directory |
| --- | --- | --- |
| Debian / Ubuntu | `undercroft-receiver-2.0.5-beta4-amd64.deb` | `sudo apt install ./undercroft-receiver-2.0.5-beta4-amd64.deb` |
| Fedora / RHEL-compatible | `undercroft-receiver-2.0.5-0.1.beta4.x86_64.rpm` | `sudo dnf install ./undercroft-receiver-2.0.5-0.1.beta4.x86_64.rpm` |
| Arch / CachyOS | `undercroft-receiver-2.0.5.beta4-1-x86_64.pkg.tar.zst` | `sudo pacman -U ./undercroft-receiver-2.0.5.beta4-1-x86_64.pkg.tar.zst` |

Use a current distribution release. The Debian package targets Debian 13 / Ubuntu 24.04 family dependencies. The RPM is intended for Fedora and Enterprise Linux 9 or newer; Enterprise Linux may need an additional repository for OpenAL Soft. The beta packages are local, unsigned packages, not signed distribution repository packages. Verify the downloaded asset against the supplied SHA-256 checksum before installing. If policy requires signed packages, do not disable that policy to install this beta.

## What changed

The tuner and input buttons stay aligned. The receiver strip shows the name, location, protocol, address and status where available. Long details scroll; hover or Tab to pause. Clear **Scroll details** to keep it still. Schedule listings do not verify reception.

The optional **Weather** control is off by default. Enter a US ZIP code or city only if you want a local reading. Place searches use Open-Meteo or Zippopotam.us; forecasts use rounded coordinates and do not request device location.

Report bugs in [GitHub Issues](https://github.com/undercroft-productions/undercroft-receiver-public/issues). Include the distro/version, X11 or Wayland, receiver type, steps, and what you saw or heard. Do not include private receiver URLs or passwords.

## Listen

1. Open **Undercroft Receiver** from your apps menu, or run `undercroft-receiver` in a terminal.
2. Start with a listed KiwiSDR receiver, or choose KiwiSDR/UberSDR and enter the receiver's base address, without a path or query.
3. Enter `9395` in kHz, select AM, and click **Start receiver**. For a particular broadcast, reception varies by receiver, time, and propagation.
4. Use **Stop receiver** to disconnect before switching receiver. **Ctrl+L** focuses the frequency field; Enter tunes. Presets can be recalled by double-clicking them.

Settings live in `${XDG_CONFIG_HOME:-$HOME/.config}/undercroft-receiver/settings.json`.

## Build

With the .NET 10 SDK installed, run `dotnet run --project linux/Undercroft.Linux.csproj`, or run
`tools/package-linux.sh` from the checkout to produce the three self-contained packages and checksums in `out/linux`.
Packaging additionally requires `dpkg-deb`, `rpmbuild`, ImageMagick `convert`, GNU utilities and `zstd`;
`bsdtar` can generate the optional pacman package manifest.

[Report a bug](https://github.com/undercroft-productions/undercroft-receiver-public/issues/new) with the version, operating system, exact error, and steps. Please omit credentials and private receiver addresses.

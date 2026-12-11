# Undercroft Receiver 2.0.7 for Linux

Stable, receive-only shortwave listening for x86-64 Linux desktops. No radio hardware or separate .NET install required. The app uses X11, or XWayland on Wayland desktops, and OpenAL Soft for audio.

| Family | Asset | Command from your download directory |
| --- | --- | --- |
| Debian / Ubuntu | `undercroft-receiver-2.0.7-amd64.deb` | `sudo apt install ./undercroft-receiver-2.0.7-amd64.deb` |
| Fedora / RHEL-compatible | `undercroft-receiver-2.0.7-1.x86_64.rpm` | `sudo dnf install ./undercroft-receiver-2.0.7-1.x86_64.rpm` |
| Arch / CachyOS | `undercroft-receiver-2.0.7-1-x86_64.pkg.tar.zst` | `sudo pacman -U ./undercroft-receiver-2.0.7-1-x86_64.pkg.tar.zst` |

These are unsigned packages, not packages from distribution repositories. Verify them against the release's SHA-256 checksums. If your system requires signed packages, do not turn off verification to install them. RHEL-family systems need an available OpenAL Soft package. The package metadata is not a claim that every distribution or desktop was tested.

## Listen

Start with a receiver in **Library → Receivers**, enter `9395` kHz in AM, and choose **Start receiver**. **Stop receiver** disconnects. **On Air** can filter schedules and search by frequency, station, or program; a schedule listing is not a verified signal. **Find clearest** is optional and samples up to three eligible public receivers. It is not a station identification.

**Listening View** tucks away the receiver controls and side bay. **Freeze display** holds the live spectrum picture while audio keeps playing. Spectrum color is relative to the data supplied by the receiver; it is not a calibrated strength scale. On audio-only receivers the app shows an honest audio indicator rather than a fake waterfall.

WAV recordings are visible under **Library → Logbook** and stored in `${XDG_CONFIG_HOME:-$HOME/.config}/undercroft-receiver/airchecks`. An upgrade through the regular system package manager leaves the user configuration and recordings in place.

## Build

With the .NET 10 SDK installed, run `dotnet run --project linux/Undercroft.Linux.csproj`. Run `tools/package-linux.sh` to build the three self-contained packages. Packaging needs `dpkg-deb`, `rpmbuild`, `zstd`, and standard GNU utilities. `bsdtar` writes the optional pacman package manifest.

Linux's `Workstation` snapshot preserves the source reconstructed from the project's unpublished 2.0.6 test build plus the handwritten Spectrum Glass display and adaptive control strip. The Mac and Windows project files do not build this snapshot.

[Report a bug](https://github.com/undercroft-productions/undercroft-receiver-public/issues). Include the app version, distro, desktop session, and receiver type. Omit credentials and private receiver addresses.

# Preparing the release

Build and test with the Windows workflow for the exact commit you intend to publish. Upload the nested `Undercroft-Receiver-Windows-x64.zip` and its `.sha256` file as release assets. Do not reuse historic private demo EXEs or the CI wrapper ZIP.

The downloaded ZIP requires the installed Microsoft .NET 10 Desktop Runtime (x64); it deliberately omits the Microsoft Windows .NET runtime packs and apphost. The MIT launcher uses the installed Windows system libraries and locates the installed dotnet host. CI opens the packaged EXE, not a different executable. The package contains the project, KiwiDX, NAudio, and ZstdSharp licenses and the service/privacy notices. The launcher is not signed. The release is receive-only.

Suggested release notes: Undercroft Receiver is a Windows listening console for KiwiSDR and compatible OpenWebRX receivers, with presets, scheduled broadcasts, WAV airchecks, and weatherfax/SSTV. Download the ZIP, install the official .NET 10 Desktop Runtime (Windows x64) if needed, extract all files, and run Undercroft Receiver.exe. Classic WebSDR opens in your browser.

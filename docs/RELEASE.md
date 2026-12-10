# Preparing the Windows release

In a clean checkout of the release commit, run `python tools/package-windows.py` (Python 3, Git, and the .NET 10 SDK). On Windows, `tools/Package-Windows.ps1` invokes the same recipe. On any host, pass a destination directory or `--test` for a private testing ZIP.

The build creates a fresh framework-dependent Windows x64 apphost with the application version and source revision. The package tool verifies the launcher architecture, app binding and version before and after zipping, and records the SDK, revision and file hashes in `BUILD-MANIFEST.txt`. The .NET apphost license and third-party notices are included. Do not substitute a previously released EXE or wrapper ZIP.

Before publication, download the staged ZIP, check the checksum, extract it normally and exercise that exact EXE on Windows x64:
- Confirm Explorer's file/product version and start it with the Microsoft .NET 10 Desktop Runtime x64.
- Check a Windows installation with no .NET 10 Desktop Runtime and another with only its x86 package. The launcher should identify the missing x64 runtime. Do not alter a user's installed runtimes to perform this check.
- Run the packaged executable with `--smoke-ui` on Windows and run the receiver loopback suite. Check On Air, Presets, resize and display scaling on a real desktop.
- Publish only the verified ZIP and companion SHA-256 from the same tag.

The launcher is unsigned and does not contain the Desktop Runtime. Extract all files together. This is a receive-only app.

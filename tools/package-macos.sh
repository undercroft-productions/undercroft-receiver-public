#!/usr/bin/env bash
# Cross-build an Apple Silicon tester ZIP. This is not a notarized build.
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
cd "$repo"
dest="${1:-$repo/out/mac}"
mkdir -p "$dest"
dest="$(cd "$dest" && pwd)"
dotnet="${DOTNET:-dotnet}"
revision="$(git rev-parse HEAD)"
runtime_version=10.0.16
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
app="$stage/Undercroft Receiver.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
"$dotnet" publish mac/Undercroft.Mac.csproj -c Release -r osx-arm64 --self-contained \
    -p:RuntimeFrameworkVersion="$runtime_version" -p:SourceRevisionId="$revision" -o "$app/Contents/MacOS"
rm -f "$app/Contents/MacOS/UndercroftReceiver.pdb"
chmod 755 "$app/Contents/MacOS/UndercroftReceiver"
cp mac/Info.plist "$app/Contents/Info.plist"
cp mac/Receiver.icns "$app/Contents/Resources/"
cp LICENSE THIRD-PARTY-*.txt mac/THIRD-PARTY-MAC.txt "$app/Contents/Resources/"
packages="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
runtime="$packages/microsoft.netcore.app.runtime.osx-arm64/$runtime_version"
cp "$runtime/LICENSE.TXT" "$app/Contents/Resources/DOTNET-LICENSE.txt"
cp "$runtime/THIRD-PARTY-NOTICES.TXT" "$app/Contents/Resources/DOTNET-NOTICES.txt"
cp "$packages/skiasharp.nativeassets.macos/2.88.9/LICENSE.txt" "$app/Contents/Resources/SKIASHARP-LICENSE.txt"
cp "$packages/harfbuzzsharp.nativeassets.macos/8.3.1.1/LICENSE.txt" "$app/Contents/Resources/HARFBUZZSHARP-LICENSE.txt"
cp mac/READ-ME-FIRST.txt docs/DESKTOP-PARITY.md "$stage/"
printf 'Undercroft Receiver 2.0.5 Mac Beta 5
Source revision: %s
Runtime: osx-arm64 .NET %s
' \
    "$revision" "$runtime_version" > "$app/Contents/Resources/BUILD-MANIFEST.txt"
if [[ "$(uname -s)" = Darwin ]]; then
    codesign --force --deep --sign - "$app"
    codesign --verify --deep --strict "$app"
fi
archive=Undercroft-Receiver-Mac-Beta-5-arm64.zip
rm -f "$dest/$archive"
(cd "$stage" && zip -q -r "$dest/$archive" "Undercroft Receiver.app" READ-ME-FIRST.txt DESKTOP-PARITY.md)
(cd "$dest" && shasum -a 256 "$archive" > "$archive.sha256")

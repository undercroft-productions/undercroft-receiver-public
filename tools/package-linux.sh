#!/usr/bin/env bash
# Build one self-contained runtime, then package identical payloads for three families.
set -euo pipefail
repo=$(cd "$(dirname "$0")/.." && pwd)
cd "$repo"
dest=${1:-"$repo/out/linux"}
mkdir -p "$dest"
dest=$(cd "$dest" && pwd)
for tool in dpkg-deb rpmbuild convert zstd tar; do
    command -v "$tool" >/dev/null || { echo "Missing build tool: $tool" >&2; exit 1; }
done
temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT
export SOURCE_DATE_EPOCH=${SOURCE_DATE_EPOCH:-$(git log -1 --format=%ct)}
app=undercroft-receiver
stage="$temp/stage"
appdir="$stage/usr/lib/$app"
licensedir="$stage/usr/share/licenses/$app"
version=2.0.5
revision="$(git rev-parse HEAD)"
dotnet=${DOTNET:-dotnet}
runtime=10.0.16
"$dotnet" publish linux/Undercroft.Linux.csproj -c Release -r linux-x64 --self-contained \
    -p:RuntimeFrameworkVersion="$runtime" -p:SourceRevisionId="$revision" -o "$appdir"
rm -f "$appdir/UndercroftReceiver.pdb"
chmod 755 "$appdir/UndercroftReceiver"
install -Dm755 "packaging/linux/$app" "$stage/usr/bin/$app"
install -Dm644 "packaging/linux/$app.desktop" "$stage/usr/share/applications/$app.desktop"
install -Dm644 linux/README.md "$stage/usr/share/doc/$app/README.md"
install -Dm644 docs/DESKTOP-PARITY.md "$stage/usr/share/doc/$app/DESKTOP-PARITY.md"
printf 'Undercroft Receiver %s Linux Beta 4
Source revision: %s
Runtime: linux-x64 .NET %s
' \
    "$version" "$revision" "$runtime" > "$stage/usr/share/doc/$app/BUILD-MANIFEST.txt"
icondir="$stage/usr/share/icons/hicolor/256x256/apps"
mkdir -p "$icondir" "$licensedir"
convert 'src/receiver.ico[6]' "$icondir/$app.png"
cp LICENSE THIRD-PARTY-*.txt "$licensedir/"
cp mac/THIRD-PARTY-MAC.txt "$licensedir/THIRD-PARTY-DESKTOP.txt"
sed -i '1c\Dependencies specific to the Avalonia desktop application:' "$licensedir/THIRD-PARTY-DESKTOP.txt"
packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
cp "$packages/microsoft.netcore.app.runtime.linux-x64/$runtime/LICENSE.TXT" "$licensedir/DOTNET-LICENSE.txt"
cp "$packages/microsoft.netcore.app.runtime.linux-x64/$runtime/THIRD-PARTY-NOTICES.TXT" "$licensedir/DOTNET-NOTICES.txt"
cp "$packages/skiasharp.nativeassets.linux/2.88.9/LICENSE.txt" "$licensedir/SKIASHARP-LICENSE.txt"
cp "$packages/harfbuzzsharp.nativeassets.linux/8.3.1.1/LICENSE.txt" "$licensedir/HARFBUZZSHARP-LICENSE.txt"
cp "$licensedir/LICENSE" "$stage/usr/share/doc/$app/copyright"

# Debian / Ubuntu.
mkdir "$stage/DEBIAN"
cat > "$stage/DEBIAN/control" <<CONTROL
Package: $app
Version: $version~beta4-1
Section: hamradio
Priority: optional
Architecture: amd64
Maintainer: Undercroft Productions <undercroft-productions@users.noreply.github.com>
Homepage: https://github.com/undercroft-productions/undercroft-receiver-public
Installed-Size: $(du -sk "$stage/usr" | cut -f1)
Depends: libc6 (>= 2.34), libgcc-s1, libstdc++6, libgssapi-krb5-2, libicu76 | libicu74 | libicu77 | libicu78, libssl3t64 | libssl3, zlib1g, libopenal1, libfontconfig1, libfreetype6, libx11-6, libice6, libsm6, libxext6, libxi6, libxrandr2, libxcursor1, libxcb1, libxrender1, ca-certificates
Recommends: fonts-dejavu-core
Description: Desktop listening console for network SDR receivers
 Undercroft Receiver is a listening console for network SDR receivers
 with controls styled after vintage hi-fi equipment. This is an x86-64 beta
 for X11 or XWayland; no separate .NET installation is required.
CONTROL
deb="$dest/${app}-${version}-beta4-amd64.deb"
dpkg-deb --root-owner-group -Zxz -z4 --build "$stage" "$deb"
rm -rf "$stage/DEBIAN"

# Fedora / Enterprise Linux (OpenAL Soft may require an additional repository).
rpmwork="$temp/rpm"
rpmbuild -bb --target x86_64 --define "_topdir $rpmwork" --define "_dbpath $rpmwork/db" --define "stagedir $stage" "packaging/linux/$app.spec"
rpm="$dest/$app-$version-0.1.beta4.x86_64.rpm"
cp "$rpmwork/RPMS/x86_64/$(basename "$rpm")" "$rpm"

# Arch and derivatives. Pacman uses .PKGINFO plus the staged files.
size=$(du -sb "$stage/usr" | cut -f1)
cat > "$stage/.PKGINFO" <<PKGINFO
pkgname = $app
pkgbase = $app
pkgver = $version.beta4-1
pkgdesc = Desktop listening console for network SDR receivers
url = https://github.com/undercroft-productions/undercroft-receiver-public
builddate = $SOURCE_DATE_EPOCH
packager = Undercroft Productions
size = $size
arch = x86_64
license = MIT
depend = glibc
depend = gcc-libs
depend = krb5
depend = icu
depend = openssl
depend = zlib
depend = openal
depend = fontconfig
depend = freetype2
depend = libx11
depend = libice
depend = libsm
depend = libxext
depend = libxi
depend = libxrandr
depend = libxcursor
depend = libxcb
depend = libxrender
depend = ca-certificates
optdepend = ttf-dejavu: additional desktop fonts
PKGINFO
arch="$dest/$app-$version.beta4-1-x86_64.pkg.tar.zst"
if command -v bsdtar >/dev/null; then
    # Prefer pacman's normal mtree convention when libarchive tools are installed.
    (cd "$stage" && LC_ALL=C bsdtar -cnf - --format=mtree --options='!all,use-set,type,uid,gid,mode,time,size,sha256' --uid 0 --gid 0 .PKGINFO usr | gzip -n > .MTREE )
    entries=(.PKGINFO .MTREE usr)
else
    entries=(.PKGINFO usr)
fi
tar -C "$stage" --sort=name --numeric-owner --owner=0 --group=0 --mtime="@$SOURCE_DATE_EPOCH" -cf - "${entries[@]}" | zstd -q -f -12 -T2 -o "$arch"
(cd "$dest" && sha256sum "$(basename "$deb")" "$(basename "$rpm")" "$(basename "$arch")" > SHA256SUMS)

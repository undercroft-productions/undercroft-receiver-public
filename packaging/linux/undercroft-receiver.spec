Name:           undercroft-receiver
Version:        2.0.5
Release:        0.1.beta4
Summary:        Desktop listening console for network SDR receivers
License:        MIT
URL:            https://github.com/undercroft-productions/undercroft-receiver-public
ExclusiveArch:  x86_64
AutoReqProv:    no
Requires:       glibc, libgcc, libstdc++, krb5-libs, libicu, openssl-libs, zlib
Requires:       openal-soft, fontconfig, freetype, libX11, libICE, libSM, libXext
Requires:       libXi, libXrandr, libXcursor, libxcb, libXrender, ca-certificates
# Keep the already published runtime identical among the three package formats.
%global __os_install_post %{nil}
%global _binary_payload w4.xzdio
%global _rpmformat 4

%description
Undercroft Receiver is a listening console for network SDR receivers
with controls styled after vintage hi-fi equipment. This self-contained
Linux beta runs on x86-64 desktops using X11 or XWayland.

%install
cp -a "%{stagedir}/." "%{buildroot}/"

%files
/usr/bin/undercroft-receiver
%dir /usr/lib/undercroft-receiver
/usr/lib/undercroft-receiver/*
/usr/share/applications/undercroft-receiver.desktop
/usr/share/icons/hicolor/256x256/apps/undercroft-receiver.png
%license /usr/share/licenses/undercroft-receiver/*
%doc /usr/share/doc/undercroft-receiver/*

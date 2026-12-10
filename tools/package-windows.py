#!/usr/bin/env python3
"""Build one reproducible, framework-dependent Windows x64 ZIP from a clean commit."""
from argparse import ArgumentParser
from hashlib import sha256
import io
import json
import os
from pathlib import Path
import re
import struct
import subprocess
import tempfile
import tarfile
import xml.etree.ElementTree as ET
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
DOTNET = os.environ.get("DOTNET", "dotnet")
PROJECT = ROOT / "src/Undercroft.csproj"
STEM = "Undercroft Receiver"
APPHOST_PACK = "microsoft.netcore.app.host.win-x64"
NOTICES = ("LICENSE", "THIRD-PARTY-KIWIDX.txt", "THIRD-PARTY-NAUDIO.txt", "THIRD-PARTY-ZSTDSHARP.txt",
           "docs/THIRD-PARTY.md", "docs/PRIVACY.md", "docs/RECEIVERS.md", "docs/CW-DESK.md", "docs/SIGNAL-DESK.md", "tools/README-FIRST.txt")
ALLOWED = re.compile(r"Undercroft Receiver\.(exe|dll|deps\.json|runtimeconfig\.json)|ZstdSharp\.dll|NAudio(?:\.[a-zA-Z0-9]+)*\.dll")


def run(*args):
    return subprocess.check_output(args, cwd=ROOT, text=True).strip()


def check_pe(app, version, revision):
    pe = struct.unpack_from("<I", app, 0x3c)[0]
    if app[:2] != b"MZ" or app[pe:pe + 6] != b"PE\0\0\x64\x86":
        raise ValueError("Expected a Windows x64 PE launcher.")
    if struct.unpack_from("<H", app, pe + 24)[0] != 0x20b or struct.unpack_from("<H", app, pe + 24 + 68)[0] != 2:
        raise ValueError("Expected a PE32+ GUI launcher.")
    resource = (version + "+" + revision).encode("utf-16le")
    if resource not in app or (STEM + ".dll").encode() not in app:
        raise ValueError("Launcher does not contain this application's release version, revision and DLL binding.")



def pe_text(app):
    pe = struct.unpack_from("<I", app, 0x3c)[0]
    count, optional = struct.unpack_from("<H12xH", app, pe + 6)
    table = pe + 24 + optional
    for at in range(table, table + count * 40, 40):
        if app[at:at + 8].rstrip(b"\0") == b".text":
            length, offset = struct.unpack_from("<II", app, at + 16)
            return app[offset:offset + length]
    raise ValueError("Missing native code section.")


def select_apphost_pack(assets, exe):
    roots = list(map(Path, assets["packageFolders"]))
    sdk = run(DOTNET, "--version")
    for line in run(DOTNET, "--list-sdks").splitlines():
        if line.startswith(sdk + " [") and line.endswith("]"):
            roots.append(Path(line.split("[", 1)[1][:-1]).parent / "packs")
    sections = pe_text(exe)
    for root in roots:
        for name in (APPHOST_PACK, "Microsoft.NETCore.App.Host.win-x64"):
            for pack in sorted((root / name).glob("*"), reverse=True):
                template = pack / "runtimes" / "win-x64" / "native" / "apphost.exe"
                if template.is_file() and (pack / "LICENSE.TXT").is_file() and pe_text(template.read_bytes()) == sections:
                    return pack
    raise ValueError("Could not match the apphost's native code to an installed Microsoft host pack and notices.")


def main():
    parser = ArgumentParser()
    parser.add_argument("destination", nargs="?", type=Path, default=ROOT / "dist")
    parser.add_argument("--test", action="store_true", help="Label this archive as a private test build.")
    args = parser.parse_args()
    if run("git", "status", "--porcelain"):
        raise ValueError("Build a clean checkout. Commit edits before packaging.")
    revision = run("git", "rev-parse", "HEAD")
    version = ET.parse(PROJECT).findtext("./PropertyGroup/Version")
    if not version or not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError("Expected a numeric project version.")
    target = args.destination.resolve()
    target.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as work:
        stage = Path(work)
        source = stage / "source"
        source.mkdir()
        # Export the tracked tree so an old obj/bin or launcher's files can never enter the build.
        tracked = subprocess.check_output(["git","archive",revision], cwd=ROOT)
        with tarfile.open(fileobj=io.BytesIO(tracked)) as tar:
            tar.extractall(source, filter="data")
        obj = source / "src" / "obj"
        output = stage / "publish"
        subprocess.run([DOTNET, "publish", str(source / "src" / PROJECT.name), "-c", "Release", "-r", "win-x64", "--self-contained", "false",
                        "-p:PublishSingleFile=false", "-p:UseAppHost=true", "-p:DebugType=none",
                        "-p:AppHostDotNetSearch=Global", "-p:IncludeSourceRevisionInInformationalVersion=true",
                        f"-p:SourceRevisionId={revision}", "-o", str(output)], cwd=source, check=True)
        assets = json.loads((obj / "project.assets.json").read_text(encoding="utf-8"))
        files = {}
        for path in output.iterdir():
            if not path.is_file() or not ALLOWED.fullmatch(path.name):
                raise ValueError(f"Unexpected publish output: {path.name}")
            files[path.name] = path.read_bytes()
        exe = files[STEM + ".exe"]
        check_pe(exe, version, revision)
        pack = select_apphost_pack(assets, exe)
        runtime = pack.name
        if (version + "+" + revision).encode() not in files[STEM + ".dll"]:
            raise ValueError("Managed DLL revision does not match source.")
        runtimeconfig = json.loads(files[STEM + ".runtimeconfig.json"])["runtimeOptions"]
        names = {x["name"] for x in runtimeconfig["frameworks"]}
        if "Microsoft.WindowsDesktop.App" not in names:
            raise ValueError("Expected a framework-dependent Windows Desktop application.")
        files.update({Path(p).name:(ROOT / p).read_bytes() for p in NOTICES})
        files["DOTNET-APPHOST-LICENSE.txt"] = (pack / "LICENSE.TXT").read_bytes()
        files["DOTNET-APPHOST-NOTICES.txt"] = (pack / "THIRD-PARTY-NOTICES.TXT").read_bytes()
        hashes = "\n".join(f"{sha256(v).hexdigest()}  {k}" for k,v in sorted(files.items()))
        files["BUILD-MANIFEST.txt"] = (f"Undercroft Receiver {version}\nSource revision: {revision}\n"
            f".NET SDK: {run(DOTNET, '--version')}\nWindows x64 apphost pack: {runtime}\n\nSHA-256\n{hashes}\n").encode()
        suffix = "-Test" if args.test else ""
        basename = f"Undercroft-Receiver-{version}-Windows-x64{suffix}"
        dest = target / (basename + ".zip")
        tmp = target / (basename + ".zip.tmp")
        try:
            with ZipFile(tmp, "w", compression=ZIP_DEFLATED) as z:
                for name, payload in sorted(files.items()):
                    # DOS timestamp is stable and independent of the build machine.
                    entry = ZipInfo(name)
                    entry.compress_type = ZIP_DEFLATED
                    z.writestr(entry, payload)
            with ZipFile(tmp) as z:
                if z.testzip() is not None or set(z.namelist()) != set(files):
                    raise ValueError("ZIP verification failed.")
                check_pe(z.read(STEM + ".exe"), version, revision)
                if any(z.read(k) != v for k, v in files.items()):
                    raise ValueError("Packaged bytes differ from the verified build output.")
            tmp.replace(dest)
        finally:
            tmp.unlink(missing_ok=True)
        (target / (basename + ".sha256")).write_text(f"{sha256(dest.read_bytes()).hexdigest()}  {dest.name}\n", encoding="ascii")
        print(f"Verified Windows package: {dest.name} ({revision})")


if __name__ == "__main__":
    main()

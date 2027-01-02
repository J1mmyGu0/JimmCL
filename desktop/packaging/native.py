"""Build native Linux desktop packages from one staged, self-contained JimmCL ZIP.

Requires nFPM (tested with 2.49.2). Use --nfpm or set NFPM if it is not on PATH.
The staging root contains usr/lib/jimmcl, usr/bin/jimmcl and desktop integration.
No elevated privileges, installation hooks or target-architecture tools required.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory


# Self-contained .NET still needs platform libraries. RPM soname requirements work
# even when Fedora and openSUSE use different names for the same library package.
DEPENDENCIES = {
    "deb": [
        "ca-certificates", "libc6 (>= 2.28)", "libgcc-s1", "libstdc++6", "libgssapi-krb5-2",
        "libicu78 | libicu76 | libicu74 | libicu72 | libicu70", "libssl3t64 | libssl3",
        "zlib1g", "tzdata", "libfontconfig1", "libice6", "libsm6", "libx11-6", "libxext6",
        "libxfixes3", "libxrandr2", "libxi6", "libxcursor1", "libgl1", "xdg-utils",
    ],
    "rpm": [
        "/bin/sh", "ca-certificates", "glibc >= 2.28", "libicu", "xdg-utils",
        *[f"lib{name}()(64bit)" for name in (
            "gcc_s.so.1", "stdc++.so.6", "gssapi_krb5.so.2", "ssl.so.3", "z.so.1",
            "fontconfig.so.1", "ICE.so.6", "SM.so.6", "X11.so.6", "Xext.so.6", "Xfixes.so.3",
            "Xrandr.so.2", "Xi.so.6", "Xcursor.so.1", "GL.so.1",
        )],
    ],
    "archlinux": [
        "sh", "ca-certificates", "glibc", "gcc-libs", "krb5", "icu", "openssl", "zlib",
        "tzdata", "fontconfig", "libice", "libsm", "libx11", "libxext", "libxfixes",
        "libxrandr", "libxi", "libxcursor", "libglvnd", "xdg-utils",
    ],
}


def contents(root, arch):
    # Read the modes from the original manifest: a Windows staging host cannot
    # infer Linux execute permissions from the extracted files.
    app = root / "usr/lib/jimmcl"
    manifest = app / "JimmCL.portable.json"
    data = json.loads(manifest.read_bytes())
    if data["rid"] != f"linux-{arch}" or data["format"] != 1:
        raise ValueError("Wrong platform or unsupported portable manifest")
    host = app / "JimmCL"
    elf = host.read_bytes()[:20]
    machine = {"x64": 62, "arm64": 183}[arch]
    if elf[:6] != b"\x7fELF\x02\x01" or int.from_bytes(elf[18:20], "little") != machine:
        raise ValueError("Wrong executable architecture")
    entries = {item["path"]: item for item in data["files"]}
    if len(entries) != len(data["files"]) or not entries["JimmCL"]["executable"]:
        raise ValueError("Duplicate entries or non-executable launcher")
    if "docs/licenses/PCL-LICENSE" not in entries and "LICENCE" not in entries:
        raise ValueError("Missing PCL license notice")
    for required in ("JIMMCL-TERMS.md", "JimmCL.dll", "libcoreclr.so"):
        if required not in entries:
            raise ValueError(f"Missing {required}")
    wrapper = root / "usr/bin/jimmcl"
    desktop = root / "usr/share/applications/io.github.j1mmygu0.jimmcl.desktop"
    icons = set(root.glob("usr/share/icons/hicolor/*/apps/jimmcl.png"))
    if not icons or not wrapper.is_file() or not desktop.is_file():
        raise ValueError("Missing desktop integration")
    for path in sorted(root.rglob("*")):
        dst = "/" + path.relative_to(root).as_posix()
        if path.is_symlink() or getattr(path, "is_junction", lambda: False)():
            raise ValueError(f"Unexpected link: {dst}")
        if path.is_dir():
            # Explicitly own private directories so RPM can remove them as well.
            if path == app or app in path.parents:
                yield {"type": "dir", "dst": dst, "file_info": {"mode": 0o755}}
            continue
        execute = path == wrapper
        if app in path.parents and path != manifest:
            entry = entries.pop(path.relative_to(app).as_posix())
            if hashlib.sha256(path.read_bytes()).hexdigest() != entry["sha256"]:
                raise ValueError(f"File does not match manifest: {dst}")
            execute = entry["executable"]
        elif path not in (wrapper, desktop, manifest) and path not in icons:
            raise ValueError(f"Unexpected input file: {dst}")
        yield {"src": dst[1:], "dst": dst, "file_info": {"mode": 0o755 if execute else 0o644}}
    if entries:
        raise ValueError(f"Incomplete portable application: {list(entries)}")


def build(root, arch, version, output, nfpm):
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
        raise ValueError("Expected a stable version without the v prefix")
    nfpm = shutil.which(nfpm)
    if not nfpm:
        raise FileNotFoundError("Install nFPM or pass --nfpm PATH")
    nfpm = str(Path(nfpm).resolve())
    root, output = root.resolve(), output.resolve()
    if root == output or root in output.parents:
        raise ValueError("Output must be outside the staging root")
    maintainer = "JimmCL <J1mmyGu0@users.noreply.github.com>"
    config = {
        "name": "jimmcl", "platform": "linux", "arch": "amd64" if arch == "x64" else arch,
        "version": version, "version_schema": "none", "release": "1", "section": "games",
        "description": "Jimm Craft Launcher, an independently maintained PCL derivative for Minecraft Java Edition",
        "maintainer": maintainer, "vendor": "叶满径", "homepage": "https://github.com/J1mmyGu0/JimmCL",
        "license": "Multiple licenses (see bundled license and third-party notices)",
        "archlinux": {"packager": maintainer},
        "rpm": {"buildhost": "jimmcl", "summary": "Jimm Craft Launcher for Minecraft Java Edition"},
        "disable_globbing": True, "contents": list(contents(root, arch)),
        "overrides": {name: {"depends": deps} for name, deps in DEPENDENCIES.items()},
    }
    platform = "x86_64" if arch == "x64" else "aarch64"
    names = {
        "deb": f"JimmCL-v{version}-linux-{arch}.deb",
        "rpm": f"JimmCL-v{version}-linux-{arch}.rpm",
        "archlinux": f"jimmcl-{version}-1-{platform}.pkg.tar.zst",
    }
    output.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(prefix="nfpm-", dir=output) as temp:
        env = dict(os.environ, TEMP=temp, TMP=temp, TMPDIR=temp)
        spec = Path(temp) / "package.json"
        spec.write_text(json.dumps(config), encoding="utf-8")
        for fmt, name in names.items():
            subprocess.run([nfpm, "package", "-f", spec, "-p", fmt, "-t", Path(temp) / name],
                           cwd=root, env=env, check=True)
        for name in names.values():
            (Path(temp) / name).replace(output / name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--arch", choices=["x64", "arm64"], required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--nfpm", default=os.environ.get("NFPM", "nfpm"))
    build(**vars(parser.parse_args()))

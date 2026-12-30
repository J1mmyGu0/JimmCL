"""Expand a verified JimmCL portable ZIP into a clean native package root."""
import argparse
from hashlib import sha256
import json
from pathlib import Path, PurePosixPath
import shutil
import stat
import struct
from zipfile import ZipFile

import package


def stage(archive: Path, root: Path, arch: str, expected: str, require_catalog: bool):
    if sha256(archive.read_bytes()).hexdigest() != expected:
        raise ValueError("Archive checksum mismatch")
    catalog = package.catalog_resource(False) if require_catalog else None
    if require_catalog and not catalog:
        raise ValueError("Missing distribution profile")
    root.mkdir(parents=True, exist_ok=False)
    app = root / "usr/lib/jimmcl"
    with ZipFile(archive) as z:
        inventory = json.loads(z.read("JimmCL.portable.json"))
        files = {f["path"]: f for f in inventory["files"]}
        if (inventory["rid"] != f"linux-{arch}" or inventory["format"] != 1
                or len(files) != len(inventory["files"]) or len(z.namelist()) != len(files) + 1
                or set(z.namelist()) != set(files) | {"JimmCL.portable.json"}):
            raise ValueError("Invalid portable inventory")
        for info in z.infolist():
            name = info.filename
            path = PurePosixPath(name)
            if (path.is_absolute() or ".." in path.parts or "\\" in name or ":" in name
                    or name != path.as_posix() or not stat.S_ISREG(info.external_attr >> 16)):
                raise ValueError("Invalid portable entry")
            data = z.read(info)
            if name in files and sha256(data).hexdigest() != files[name]["sha256"]:
                raise ValueError(f"Invalid content for {name}")
            if name in ("createdump", "JimmCL") or name.endswith(".so"):
                if (not data.startswith(b"\x7fELF\x02\x01")
                        or struct.unpack_from("<H", data, 18)[0] != {"x64": 62, "arm64": 183}[arch]
                        or not info.external_attr >> 16 & 0o111):
                    raise ValueError(f"Invalid architecture or permissions for {name}")
            dest = app / path
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(data)
            dest.chmod(0o755 if info.external_attr >> 16 & 0o111 else 0o644)
    if require_catalog:
        package.verify_catalog(app, catalog)
    framework = json.loads((app / "JimmCL.runtimeconfig.json").read_bytes())["runtimeOptions"]["includedFrameworks"]
    if not any(f["name"] == "Microsoft.NETCore.App" and f["version"].startswith("10.") for f in framework):
        raise ValueError("Expected the self-contained .NET 10 runtime")
    binary = root / "usr/bin/jimmcl"
    binary.parent.mkdir(parents=True)
    binary.write_bytes(b'#!/bin/sh\nexec /usr/lib/jimmcl/JimmCL "$@"\n')
    binary.chmod(0o755)
    desktop = root / "usr/share/applications/io.github.j1mmygu0.jimmcl.desktop"
    desktop.parent.mkdir(parents=True)
    text = (app / "JimmCL.desktop").read_text(encoding="utf-8")
    text = text.replace("Exec=JimmCL\n", "Exec=jimmcl\n").replace("Icon=JimmCL\n", "Icon=jimmcl\n")
    if "Exec=jimmcl\n" not in text or "Icon=jimmcl\n" not in text:
        raise ValueError("Unexpected launcher desktop entry")
    desktop.write_text(text, encoding="utf-8", newline="\n")
    if struct.unpack_from(">II", (app / "JimmCL.png").read_bytes(), 16) != (256, 256):
        raise ValueError("Unexpected icon dimensions")
    icon = root / "usr/share/icons/hicolor/256x256/apps/jimmcl.png"
    icon.parent.mkdir(parents=True)
    shutil.copyfile(app / "JimmCL.png", icon)
    print(f"Verified linux-{arch}, {len(files) + 1} files, runtime {framework[0]['version']}, catalog check: {require_catalog}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--arch", choices=("x64", "arm64"), required=True)
    parser.add_argument("--sha256", required=True)
    parser.add_argument("--require-catalog", action="store_true")
    args = parser.parse_args()
    stage(args.archive, args.root, args.arch, args.sha256, args.require_catalog)

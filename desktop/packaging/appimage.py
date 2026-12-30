"""Build a type-2 AppImage from a JimmCL Linux package staging tree.

Use --tools to point at runtime-x86_64 and runtime-aarch64 from
https://github.com/AppImage/type2-runtime/releases/tag/continuous plus LICENSE
from commit fedfad51acc2860b2916a1eef32ba4a500ff31ef. Keep build tools outside
the repository. Install squashfs-tools with tar input and zstd support on PATH,
or use its MSYS2 distribution under <tools>/usr/bin on Windows.
"""

import argparse
import hashlib
import io
import os
from pathlib import Path
import re
import shutil
import subprocess
import tarfile
import tempfile


# Official type2-runtime release. Pin each binary before modifying its reserved
# .digest_md5 ELF section, whose offset is specific to that exact runtime.
RUNTIMES = {
    "x64": ("x86_64", 62, 932096, "617aa77314d57c8b8e4fae9c3f0b35af7b30d5529cb69e98f64f92510ed98a46"),
    "arm64": ("aarch64", 183, 923920, "9a72a744d221576c9347ec074243acc5c3c7568896b12714e0e82e9f0bf47900"),
}
LICENSE_SHA = "aa154fc9070614bbe7921f89db11efd1dba7a1f3a41685958110e2230f9c0ca1"
DESKTOP = "io.github.j1mmygu0.jimmcl.desktop"
HOST = "usr/lib/jimmcl/JimmCL"
APPRUN = b'#!/bin/sh\nset -eu\nexec "${APPDIR:-${0%/*}}/usr/lib/jimmcl/JimmCL" "$@"\n'
WRAPPER = b'#!/bin/sh\nset -eu\nexec "${0%/*}/../lib/jimmcl/JimmCL" "$@"\n'


def checked_file(path, digest):
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != digest:
        raise ValueError(f"Unrecognized AppImage dependency: {path.name}")
    return data


def add_payload(archive, root, license_data, machine, version):
    desktop = (root / "usr/share/applications" / DESKTOP).read_bytes()
    if not {b"Exec=jimmcl", b"Icon=jimmcl"}.issubset(desktop.splitlines()):
        raise ValueError("Unexpected Linux desktop entry")
    icon = (root / "usr/share/icons/hicolor/256x256/apps/jimmcl.png").read_bytes()
    extra = {
        "AppRun": APPRUN, "usr/bin/jimmcl": WRAPPER,
        "jimmcl.png": icon, ".DirIcon": icon,
        DESKTOP: desktop.rstrip() + f"\nX-AppImage-Version={version}\n".encode(),
        "usr/share/doc/jimmcl/AppImage-runtime-LICENSE": license_data,
    }
    if not (root / HOST).is_file():
        raise ValueError("Missing Linux executable")
    # Build the tar stream explicitly to preserve Unix permissions on Windows.
    for path in sorted((root / "usr").rglob("*")):
        if path.is_symlink() or not path.resolve().is_relative_to(root):
            raise ValueError(f"Untrusted package path: {path.name}")
        name = path.relative_to(root).as_posix()
        if path.is_dir() or name in extra:
            continue
        if not path.is_file():
            raise ValueError(f"Unexpected entry: {name}")
        data = path.read_bytes()
        if name == HOST or path.suffix == ".so" or data.startswith(b"\x7fELF"):
            if data[:6] != b"\x7fELF\x02\x01" or int.from_bytes(data[18:20], "little") != machine:
                raise ValueError(f"Wrong ELF architecture: {name}")
        add_file(archive, name, data)
    for name, data in extra.items():
        add_file(archive, name, data)


def add_file(archive, name, data):
    entry = tarfile.TarInfo(name)
    entry.mode = 0o755 if data.startswith((b"\x7fELF", b"#!")) else 0o644
    entry.size = len(data)
    archive.addfile(entry, io.BytesIO(data))


def build(root, arch, version, output, tools):
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?", version):
        raise ValueError("Invalid version")
    root, output, tools = (path.resolve() for path in (root, output, tools))
    if output.is_relative_to(root):
        raise ValueError("Choose an output outside the staged tree")
    rid, machine, offset, digest = RUNTIMES[arch]
    runtime = checked_file(tools / f"runtime-{rid}", digest)
    license_data = checked_file(tools / "LICENSE", LICENSE_SHA)
    if runtime[8:11] != b"AI\x02" or runtime[offset:offset+16] != bytes(16):
        raise ValueError("Unexpected AppImage runtime layout")
    mksq = shutil.which("mksquashfs", path=str(tools / "usr/bin")) or shutil.which("mksquashfs")
    if not mksq:
        raise FileNotFoundError("Install squashfs-tools with -tar and zstd support")
    output.mkdir(parents=True, exist_ok=True)
    target = output / f"JimmCL-v{version}-linux-{arch}.AppImage"
    with tempfile.TemporaryDirectory(dir=output) as tmp:
        work = Path(tmp)
        with tarfile.open(work / "app.tar", "w") as archive:
            add_payload(archive, root, license_data, machine, version)
        with (work / "app.tar").open("rb") as src:
            subprocess.run([mksq, "-", "app.sqfs", "-tar", "-comp", "zstd",
                            "-Xcompression-level", "17", "-noappend", "-all-root",
                            "-root-mode", "0755", "-default-mode", "0755", "-no-xattrs",
                            # Parallel fragment ordering varies on MSYS2.
                            "-no-fragments", "-no-progress", "-processors", "4", "-quiet"],
                           check=True, stdin=src, cwd=work,
                           env={**os.environ, "SOURCE_DATE_EPOCH": os.getenv("SOURCE_DATE_EPOCH", "0")})
        image = work / "app.AppImage"
        with image.open("w+b") as dest, (work / "app.sqfs").open("rb") as squash:
            if squash.read(4) != b"hsqs":
                raise ValueError("Missing SquashFS superblock")
            squash.seek(0)
            dest.write(runtime)
            shutil.copyfileobj(squash, dest)
            dest.seek(0)
            # Legacy AppImage metadata only. Release integrity uses SHA-256.
            checksum = hashlib.md5(usedforsecurity=False)
            for chunk in iter(lambda: dest.read(1024 * 1024), b""):
                checksum.update(chunk)
            dest.seek(offset)
            dest.write(checksum.digest())
        image.chmod(0o755)
        image.replace(target)
    return target


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", required=True, type=Path)
    parser.add_argument("--arch", required=True, choices=RUNTIMES)
    parser.add_argument("--version", required=True)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--tools", type=Path, default=Path(__file__).parent / "deps")
    print(build(**vars(parser.parse_args())))

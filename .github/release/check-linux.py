"""Validate locally built Linux packages on disposable, architecture-matched runners."""
import base64
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import subprocess
import sys
import time
from urllib.request import Request, urlopen


def fetch_part(part):
    sha = part["sha"]
    if not re.fullmatch("[0-9a-f]{40}", sha) or not 0 < part["size"] <= 2**21:
        raise ValueError("Invalid package part")
    req = Request(f"https://api.github.com/repositories/1495679693/git/blobs/{sha}",
                  headers={"Authorization": "Bearer " + os.environ["GH_TOKEN"]})
    for attempt in range(3):
        try:
            with urlopen(req, timeout=60) as response:
                blob = json.load(response)
            if blob["sha"] != sha or blob["encoding"] != "base64":
                raise ValueError("Unexpected release blob")
            data = base64.b64decode(blob["content"])
            if len(data) != part["size"]:
                raise ValueError("Invalid release part length")
            return data
        except OSError:
            if attempt == 2:
                raise
            time.sleep(2 ** attempt)


def fetch(entries, names, output):
    output.mkdir()
    with ThreadPoolExecutor(max_workers=4) as executor:
        for name in names:
            (entry,) = [e for e in entries if e["assetName"] == name]
            if not 0 < entry["size"] <= 100 * 1024**2 or len(entry["parts"]) > 128:
                raise ValueError("Invalid package size")
            digest = hashlib.sha256()
            with (output / name).open("xb") as f:
                for part, data in zip(entry["parts"], executor.map(fetch_part, entry["parts"])):
                    if f.tell() != part["offset"]:
                        raise ValueError("Invalid package offset")
                    digest.update(data)
                    f.write(data)
                if f.tell() != entry["size"] or digest.hexdigest() != entry["sha256"]:
                    raise ValueError(f"Invalid package checksum for {name}")
            print("Verified", name, flush=True)


def test(output, names, arch, machine, version):
    if "GH_TOKEN" in os.environ:
        raise RuntimeError("Run package checks in a separate step without a token")
    check = (Path.cwd() / "desktop/packaging/check-startup.py").resolve()
    hashes = {}
    for name in names:
        path = output / name
        root = output / (name + ".root")
        root.mkdir()
        print("Checking", name, flush=True)
        if name.endswith(".deb"):
            target = "amd64" if arch == "x64" else "arm64"
            for key, expected in [("Package", "jimmcl"), ("Architecture", target), ("Version", version + "-1")]:
                if subprocess.check_output(["dpkg-deb", "-f", path, key], text=True).strip() != expected:
                    raise ValueError("Incorrect DEB metadata")
            subprocess.run(["dpkg-deb", "-x", path, root], check=True)
        elif name.endswith(".rpm"):
            meta = subprocess.check_output(["rpm", "-qp", "--queryformat",
                "%{NAME} %{VERSION}-%{RELEASE} %{ARCH}", path], text=True)
            if meta != f"jimmcl {version}-1 {machine}":
                raise ValueError("Incorrect RPM metadata")
            with (output / "payload.cpio").open("wb") as stream:
                subprocess.run(["rpm2cpio", path], stdout=stream, check=True)
            subprocess.run(["bsdtar", "-xf", output / "payload.cpio"], cwd=root, check=True)
        elif name.endswith(".zst"):
            subprocess.run(["bsdtar", "-xf", path], cwd=root, check=True)
            meta = (root / ".PKGINFO").read_text().splitlines()
            if not {"pkgname = jimmcl", f"arch = {machine}", f"pkgver = {version}-1"}.issubset(meta):
                raise ValueError("Incorrect Arch metadata")
        elif name.endswith(".AppImage"):
            path.chmod(0o755)
            subprocess.run([path, "--appimage-extract"], cwd=root, stdout=subprocess.DEVNULL, check=True)
            root /= "squashfs-root"
        else:
            subprocess.run(["unzip", "-q", path], cwd=root, check=True)
        app = root if name.endswith(".zip") else root / "usr/lib/jimmcl"
        if app != root:
            desktop = root / "usr/share/applications/io.github.j1mmygu0.jimmcl.desktop"
            subprocess.run(["desktop-file-validate", desktop], check=True)
            if not os.access(root / "usr/bin/jimmcl", os.X_OK) or not (
                    root / "usr/share/icons/hicolor/256x256/apps/jimmcl.png").is_file():
                raise ValueError("Missing Linux desktop integration")
        actual = {p.relative_to(app): (hashlib.sha256(p.read_bytes()).digest(), p.stat().st_mode & 0o777)
                  for p in app.rglob("*") if p.is_file()}
        if not actual or hashes and hashes != actual:
            raise ValueError("Mismatched Linux application payloads or permissions")
        hashes = actual
        entry = root / "AppRun" if name.endswith(".AppImage") else app / "JimmCL"
        subprocess.run([sys.executable, check, entry], check=True,
                       env=dict(os.environ, XDG_DATA_HOME=str(root / "user-data")))


if __name__ == "__main__":
    if os.getenv("GITHUB_ACTIONS") != "true":
        raise SystemExit("Run on disposable GitHub Actions runners only")
    manifest = json.loads(Path("release-manifest.json").read_bytes())
    if "linuxPackages" not in manifest:
        raise SystemExit(0)
    tag = manifest["tag"]
    if not re.fullmatch(r"v2\.[0-9]+\.[0-9]+", tag):
        raise ValueError("Expected a stable desktop release")
    machine = platform.machine()
    arch = {"x86_64": "x64", "aarch64": "arm64"}[machine]
    names = [f"JimmCL-{tag}-linux-{arch}.{ext}" for ext in ("deb", "rpm", "AppImage")]
    names.append(f"jimmcl-{tag[1:]}-1-{machine}.pkg.tar.zst")
    if arch == "arm64":
        names.append(f"JimmCL-{tag}-linux-arm64.zip")
    output = Path(os.environ["RUNNER_TEMP"]) / "linux-release"
    if sys.argv[1] == "fetch":
        fetch(manifest["linuxPackages"], names, output)
    elif sys.argv[1] == "test":
        test(output, names, arch, machine, tag[1:])
    else:
        raise SystemExit("Specify fetch or test")

"""Check a --windows-single EXE with an empty .NET root and with hostfxr alone.

    python desktop/packaging/check-windows-runtime.py path/to/JimmCL.exe

Use a local .NET 10 installation of the same architecture as the EXE.
Only the test process sees the simulated roots. No installer or UI is needed.
"""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


def check(exe: Path, dotnet: Path) -> None:
    fxr = next((dotnet / "host/fxr").glob("10.*/hostfxr.dll"), None)
    if fxr is None:
        raise SystemExit("Specify --dotnet-root with a local .NET 10 installation.")

    with tempfile.TemporaryDirectory(prefix="JimmCL 测试 ") as work:
        folder = Path(work).resolve()
        host = folder / "启动器 副本.exe"
        shutil.copyfile(exe, host)
        cache = folder / "cache"
        cache.mkdir()
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE
        env = dict(os.environ, DOTNET_DISABLE_GUI_ERRORS="1", DOTNET_MULTILEVEL_LOOKUP="0",
                   DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(cache), APPDATA=str(folder / "Roaming"),
                   LOCALAPPDATA=str(folder / "Local"), TEMP=str(folder), TMP=str(folder))
        for case, expected in (("empty", 0x80008083), ("host-only", 0x80008096)):
            root = folder / case
            root.mkdir()
            if case == "host-only":
                target = root / "host/fxr" / fxr.parent.name / fxr.name
                target.parent.mkdir(parents=True)
                shutil.copyfile(fxr, target)
            env.update(DOTNET_ROOT=str(root), DOTNET_ROOT_X64=str(root), DOTNET_ROOT_ARM64=str(root))
            result = subprocess.run([host], cwd=folder, env=env, timeout=15, capture_output=True,
                                    startupinfo=startup, creationflags=subprocess.CREATE_NO_WINDOW)
            status = result.returncode & 0xFFFFFFFF
            if status != expected:
                raise SystemExit(f"{case} expected 0x{expected:08X}, got 0x{status:08X}")
            if any(cache.iterdir()) or (folder / "Local/JimmCL/DesktopBundles").exists():
                raise SystemExit(f"{case} unexpectedly extracted the desktop application")
            print(f"PASS {case} 0x{status:08X}, no desktop cache")


if __name__ == "__main__":
    if os.name != "nt":
        raise SystemExit("This test requires Windows.")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("exe", type=Path)
    parser.add_argument("--dotnet-root", type=Path, default=Path(os.environ["ProgramFiles"]) / "dotnet")
    args = parser.parse_args()
    check(args.exe, args.dotnet_root)

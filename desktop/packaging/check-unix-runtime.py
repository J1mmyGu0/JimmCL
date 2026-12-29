"""Offline Unix launcher checks. Run with Python 3.10+ and sh (Git Bash on Windows)."""
import os
from pathlib import Path
import shlex
import struct
import subprocess
import tempfile
import unittest


SHELL = "C:/Program Files/Git/bin/bash.exe" if os.name == "nt" else "/bin/sh"
TEMPLATE = Path(__file__).with_name("unix-runtime.sh").read_text(encoding="utf-8")
TARGETS = {"osx-x64": "x86_64", "osx-arm64": "arm64", "linux-x64": "x86_64", "linux-arm64": "aarch64"}
ARGS = ["--profile", "a b", "it's \"quoted\"", "", "$HOME", "*"]


def script(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    if not text.startswith("#!"):
        text = "#!/bin/sh\n" + text + "\n"
    path.write_text(text, encoding="utf-8", newline="\n")
    path.chmod(0o755)


def mock_host(root: Path, host: str) -> None:
    # PATH contains only stubs and the small set of text utilities used by the launcher.
    commands = root / "bin"
    for name in ("dirname", "head", "sed", "tr", "od", "readlink"):
        script(commands / name, f'PATH=/usr/bin:/bin exec {name} "$@"')
    system = "Darwin" if host.startswith("osx") else "Linux"
    script(commands / "uname", f'if [ "$1" = -m ]; then echo {TARGETS[host]}; else echo {system}; fi')
    script(commands / "sw_vers", "echo 14.5")
    script(commands / "sysctl", "echo 1" if host == "osx-arm64" else "echo 0")
    script(commands / "defaults", 'echo "$APPLE_LOCALE"')
    (root / "etc").mkdir()
    (root / "etc/os-release").write_bytes(b'PRETTY_NAME="Test Linux 1"\n')
    for name in ("osascript", "zenity", "kdialog", "xmessage", "notify-send"):
        script(commands / name, "printf '%s\\n' \"$@\" >>dialog\nexit \"$ANSWER\"")
    for name in ("open", "xdg-open", "gio"):
        script(commands / name, f"""printf '%s\\n' {name} "$@" >>opened""")


def runtime(root: Path, rid: str, version: str = "10.0.3") -> None:
    arm = rid.endswith("arm64")
    if rid.startswith("osx"):
        suffix, header = "dylib", struct.pack("<II", 0xFEEDFACF, 0x0100000C if arm else 0x01000007)
    else:
        suffix, header = "so", struct.pack("<16sHH", b"\x7fELF\x02\x01\x01", 3, 183 if arm else 62)
    shared = root / "shared/Microsoft.NETCore.App" / version
    for file in (root / "host/fxr/10.0.3/libhostfxr", shared / "libcoreclr", shared / "libhostpolicy"):
        file.parent.mkdir(parents=True, exist_ok=True)
        file.with_suffix("." + suffix).write_bytes(header)


class UnixRuntime(unittest.TestCase):
    def launch(self, rid, *, host=None, installed=False, invalid=False, cancel=False, lang="C",
               alpine=False, disable=False, resource=False):
        host = host or rid
        mac = host.startswith("osx")
        arch = rid.split("-")[1]
        with tempfile.TemporaryDirectory(prefix="JimmCL test ") as work:
            root = Path(work)
            mock_host(root, host)
            if alpine:
                (root / "etc/alpine-release").touch()

            bundle = root / "Tester's app"
            if rid.startswith("osx"):
                bundle = bundle / "JimmCL.app/Contents/MacOS"
            entry = bundle.parent / "Resources/unix-runtime.sh" if resource else bundle / "JimmCL"
            # Redirect system install locations only in this disposable copy.
            text = TEMPLATE.replace("@RID@", rid).replace("/etc/", "etc/").replace("/usr/", "usr/")
            script(entry, text)
            # Pass arguments inside sh to avoid Windows interpreting quotes and wildcards.
            argv = [entry.relative_to(root).as_posix(), *ARGS]
            command = shlex.join(["/bin/sh", *argv] if resource else argv)
            script(root / "run", 'export PATH="$PWD/bin"\nexec ' + command)
            script(bundle / "JimmCL.native", f"""[ "$DOTNET_ROOT_{arch.upper()}" = "$HOME/.dotnet" ] || exit 21
printf '%s\\0' "$@"
exit 37""")
            if invalid:
                for version in ("9.0.1", "10.0.1-preview", "11.0.1"):
                    runtime(root / "bad", rid, version)
                other = "arm64" if arch == "x64" else "x64"
                runtime(root / "usr/share/dotnet", rid.replace(arch, other))
            home = "user home's"
            if installed:
                runtime(root / home / ".dotnet", rid)
            env = {"HOME": home, "DOTNET_ROOT": "bad",
                   "DISPLAY": ":99", "LANG": "C" if mac else lang, "APPLE_LOCALE": lang,
                   "ANSWER": str(int(cancel)), "DOTNET_DISABLE_GUI_ERRORS": str(int(disable))}
            if os.name == "nt":
                env["SystemRoot"] = os.environ["SystemRoot"]
            result = subprocess.run([SHELL, "run"], cwd=root, env=env, capture_output=True, timeout=15)
            stderr = result.stderr.decode("utf-8")
            self.assertEqual(result.returncode, 37 if installed else 1, stderr)
            dialog = root / "dialog"
            opened = root / "opened"
            if installed:
                self.assertEqual(result.stdout, ("\0".join(ARGS) + "\0").encode())
                self.assertFalse(dialog.exists() or opened.exists(), stderr)
                return
            if disable:
                self.assertFalse(dialog.exists())
            else:
                self.assertTrue(dialog.exists(), stderr)
                self.assertIn("14.5" if mac else "Test Linux 1", dialog.read_text(encoding="utf-8"))
            if host != rid or alpine:
                self.assertIn("glibc" if alpine else host, stderr)
                self.assertNotIn("https:", stderr)
            else:
                extension = "pkg" if mac else "tar.gz"
                url = f"https://aka.ms/dotnet/10.0/dotnet-runtime-{rid}.{extension}"
                self.assertIn(url, stderr)
                if not disable:
                    label = {"zh_CN": "下载", "zh_Hant_TW": "下載", "C": "Download"}[lang]
                    self.assertIn(label + " .NET 10", dialog.read_text(encoding="utf-8"))
                if not cancel and not disable:
                    self.assertEqual(opened.read_text().splitlines(), ["open" if mac else "xdg-open", url])
                    return
            self.assertFalse(opened.exists())

    def test_missing_and_incompatible(self):
        for rid in TARGETS:
            for invalid in (False, True):
                with self.subTest(rid=rid, invalid=invalid):
                    self.launch(rid, invalid=invalid)

    def test_handoff(self):
        for rid in TARGETS:
            with self.subTest(rid=rid):
                self.launch(rid, installed=True, invalid=True)
        self.launch("osx-x64", host="osx-arm64", installed=True, resource=True)

    def test_cancel(self):
        self.launch("linux-arm64", cancel=True, lang="zh_CN")
        self.launch("osx-x64", cancel=True, lang="zh_Hant_TW")
        self.launch("linux-x64", disable=True)

    def test_wrong_build(self):
        self.launch("linux-x64", host="linux-arm64")
        self.launch("osx-arm64", host="osx-x64")
        self.launch("linux-arm64", alpine=True)


if __name__ == "__main__":
    unittest.main()

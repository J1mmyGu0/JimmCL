"""CI-only native window check on disposable macOS and Linux runners."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def check(host: Path) -> None:
    env = dict(os.environ, JIMMCL_STARTUP_TRACE="1")
    with tempfile.TemporaryFile() as errors:
        process = subprocess.Popen([host.resolve()], cwd="/", env=env, stderr=errors)
        try:
            try:
                status = process.wait(timeout=12)
            except subprocess.TimeoutExpired:
                status = process.poll()
            if status is not None:
                raise SystemExit(f"Launcher exited early (status {status})")
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
            errors.seek(0)
            log = errors.read().decode("utf-8", "replace")
            print(log[-4096:])
        if "JimmCL startup: first-frame" not in log.splitlines():
            raise SystemExit("No main window frame was observed.")


if __name__ == "__main__":
    if os.environ.get("GITHUB_ACTIONS") != "true":
        raise SystemExit("Run on a disposable GitHub Actions runner only.")
    check(Path(sys.argv[1]))

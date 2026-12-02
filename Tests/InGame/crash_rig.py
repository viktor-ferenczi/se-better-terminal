"""Replay the client crashes of DIS-0117 and DIS-0118 (SE-2176) in a running game.

Drive one Better Terminal client with an offline world open that has a cargo
container, with Enhanced Comms on and the CrashProbe folder loaded as a dev
folder plugin. Start the game with CRASHPROBE_DIR set to an empty folder and
pass the same folder here. Put se_remote.py from Remote's se-remote skill on
PYTHONPATH and SE_REMOTE_URL to the client's Remote API.

    python3 Tests/InGame/crash_rig.py --probe-dir FOLDER

The probe replays each crash in the game (see CrashProbe/Probe.cs). comms and
inventory catch the exception and report it. leak runs last: on a build
without the fix it crashes the game, as it did for the reporter. Prints one
line per scenario and PASS when none of them failed.
"""

import argparse
import sys
import time
from pathlib import Path

from se_remote import RemoteAPI

SCENARIOS = ["search", "comms", "inventory", "leak"]


def replay(api, folder: Path, name: str, timeout: float = 30) -> str:
    out = folder / "out"
    seen = out.read_text() if out.exists() else ""
    (folder / "cmd").write_text(name)
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        text = out.read_text() if out.exists() else ""
        if len(text) > len(seen):
            return text[len(seen) :].strip()
        try:
            api.ping()
        except Exception:
            return f"{name} FAIL the game crashed"
        time.sleep(0.5)
    return f"{name} FAIL no answer in {timeout:.0f} s"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--probe-dir", type=Path, required=True)
    args = parser.parse_args()
    api = RemoteAPI()
    if not api.get_state().get("ready"):
        sys.exit("FAIL no world is loaded")
    lines = [replay(api, args.probe_dir, name) for name in SCENARIOS]
    for line in lines:
        print(line, flush=True)
    failed = [line for line in lines if " PASS" not in line]
    print(
        "FAIL" if failed else "PASS",
        f"{len(lines) - len(failed)}/{len(lines)} scenarios",
    )
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

"""Replay Better Terminal client crashes and check Page Up/Down in a running game.

Covers the crashes of DIS-0117, DIS-0118 and DIS-0133 and the Page Up/Down
scrolling of DIS-0134.

Drive one Better Terminal client with an offline world open that has a cargo
container, with Enhanced Comms on and the CrashProbe folder loaded as a dev
folder plugin. Start the game with CRASHPROBE_DIR set to an empty folder and
pass the same folder here. Put se_remote.py from Remote's se-remote skill on
PYTHONPATH and SE_REMOTE_URL to the client's Remote API.

    python3 Tests/InGame/crash_rig.py --probe-dir FOLDER

The probe replays each crash in the game (see CrashProbe/Probe.cs). comms,
inventory and shipmode catch the exception and report it. pagedown and pageup
press the keys over the Control Panel's block list through Remote's input and
check that the list moved by a page. leak runs last: on a build without the
fix it crashes the game, as it did for the reporter. Prints one line per
scenario and PASS when none of them failed.
"""

import argparse
import sys
import time
from pathlib import Path

from se_remote import RemoteAPI

SCENARIOS = ["search", "comms", "inventory", "shipmode"]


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


def press(api, key: str):
    # Under an input override the cursor stays where control_hover put it;
    # without one a headless client puts it back to the window center
    api.set_input_state(keys=[key], mode="override")
    time.sleep(0.3)
    api.set_input_state(mode="override")
    time.sleep(0.3)


def first_row(api, folder: Path) -> int:
    line = replay(api, folder, "pagecheck")
    print(line, flush=True)
    try:
        return int(line.split()[-1])
    except ValueError:
        raise RuntimeError(line)


def page_keys(api, folder: Path) -> list[str]:
    ready = replay(api, folder, "pageopen")
    if " READY " not in ready:
        return [f"pagedown FAIL {ready}", "pageup FAIL skipped"]
    rows = int(ready.split()[3])
    api.set_input_state(mode="override")
    try:
        api.control_hover(name="FunctionalBlockListbox")
        time.sleep(0.3)
        top = first_row(api, folder)
        press(api, "PageDown")
        down = first_row(api, folder)
        press(api, "PageUp")
        up = first_row(api, folder)
    except RuntimeError as e:
        return [f"pagedown FAIL {e}", "pageup FAIL skipped"]
    finally:
        api.clear_input_state()
        replay(api, folder, "close")
    return [
        f"pagedown {'PASS' if top == 0 and down == rows else 'FAIL'}"
        f" first row {top} -> {down}, {rows} rows a page",
        f"pageup {'PASS' if down > 0 and up == 0 else 'FAIL'} first row {down} -> {up}",
    ]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--probe-dir", type=Path, required=True)
    args = parser.parse_args()
    api = RemoteAPI()
    if not api.get_state().get("ready"):
        sys.exit("FAIL no world is loaded")
    lines = [replay(api, args.probe_dir, name) for name in SCENARIOS]
    lines += page_keys(api, args.probe_dir)
    lines.append(replay(api, args.probe_dir, "leak"))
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

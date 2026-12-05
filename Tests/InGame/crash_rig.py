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
inventory and shipmode catch the exception and report it. The page key checks
press Page Down and Page Up through Remote's input over the Control Panel's
block list, then over the block properties, and check that each moved by one
page. leak runs last: on a build without the
fix it crashes the game, as it did for the reporter. Prints one line per
scenario and PASS when none of them failed.
"""

import argparse
import sys
import time
from pathlib import Path

from se_remote import RemoteAPI

SCENARIOS = ["search", "comms", "inventory", "shipmode"]
# Where pageopen puts Page Up and Page Down to the test: the probe's name for
# the position in pagecheck, and the control Remote hovers
PAGE_TARGETS = {"list": "FunctionalBlockListbox", "props": "PageProbeProperties"}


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


def positions(api, folder: Path) -> dict[str, float]:
    # "pagecheck cursor {X:.. Y:..} list 17 props 0.5"
    line = replay(api, folder, "pagecheck")
    words = line.split()
    try:
        return {k: float(words[words.index(k) + 1]) for k in PAGE_TARGETS}
    except ValueError:
        raise RuntimeError(line)


def page_keys(api, folder: Path) -> list[str]:
    """Page Down then Page Up over the block list, then over the block properties.

    Each key must move the hovered control by exactly one page and leave the
    other one alone."""
    ready = replay(api, folder, "pageopen")
    if " READY " not in ready:
        return [f"{target} FAIL {ready}" for target in PAGE_TARGETS.values()]
    words = ready.split()
    lines = []
    api.set_input_state(mode="override")
    try:
        for key, control in PAGE_TARGETS.items():
            page = float(words[words.index(key) + 2])
            other = next(k for k in PAGE_TARGETS if k != key)
            api.control_hover(name=control)
            time.sleep(0.3)
            top = positions(api, folder)
            press(api, "PageDown")
            down = positions(api, folder)
            press(api, "PageUp")
            up = positions(api, folder)
            moved = [top[key], down[key], up[key]]
            ok = moved == [0, page, 0] and top[other] == down[other] == up[other]
            lines.append(
                f"page keys over {key} {'PASS' if ok else 'FAIL'}"
                f" position {' -> '.join(f'{v:g}' for v in moved)},"
                f" a page is {page:g}, {other} stays at {up[other]:g}"
            )
    except RuntimeError as e:
        lines.append(f"page keys FAIL {e}")
    finally:
        api.clear_input_state()
        replay(api, folder, "close")
    return lines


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

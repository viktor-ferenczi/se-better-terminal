"""flash_rig.py on a multiplayer client (SE-2467).

Starts the Magnetar server and the headless client of chat_rig.py, with the
FlashProbe test plugin in place of ChatProbe, then runs flash_rig.py's modes
on the client. Takes chat_rig.py's environment variables. Linux only.

    uv run --with httpx python flash_mp.py bt|vanilla [flash_rig modes...]

The world is switched to creative, where the server builds the projected blocks
without components. "weld" needs survival and components in the character's
inventory on the server, which the probe can't give, so it is left out here.
"""

import os
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import chat_rig as rig  # noqa: E402
import flash_rig  # noqa: E402

rig.PROBE_SRC = HERE / "FlashProbe"
rig.PROBE_ID = "4E1B7A60-2C9D-4F83-B5E2-2467C0DE0001"
_register = rig.register_source


def register_source(sources, name, folder, file):
    if name == "chat-probe":
        return _register(sources, "flash-probe", rig.PROBE_SRC, "FlashProbe.xml")
    return _register(sources, name, folder, file)


rig.register_source = register_source
# The server's config runs in experimental mode, a client that doesn't is refused
rig.CLIENT_CFG["ExperimentalMode"] = "True"


def creative_world() -> None:
    """A creative world builds projected blocks without components or admin tools"""
    for name in ("Sandbox.sbc", "Sandbox_config.sbc"):
        rig.sub(
            rig.WORLD / name,
            r"<GameMode>\w+</GameMode>",
            "<GameMode>Creative</GameMode>",
        )


def main() -> int:
    mode = sys.argv[1]
    modes = sys.argv[2:] or ["instant", "instant:projector"]
    rig.prepare_server()
    creative_world()
    rig.prepare_client(mode)
    os.environ["FLASHPROBE_DIR"] = str(rig.PROBE)
    lines = []
    try:
        rig.start_server()
        api = rig.start_client()
        for m in modes:
            lines.append(flash_rig.run(api, rig.PROBE, m, 12, 10))
            print(lines[-1], flush=True)
    finally:
        rig.stop(rig.APPDATA / "game.pid", rig.APPDATA)
        rig.stop(rig.DS / "server.pid", rig.DS_DATA)
    failed = [line for line in lines if " PASS " not in line]
    print(
        "FAIL" if failed or not lines else "PASS",
        f"{len(lines) - len(failed)}/{len(modes)} modes",
    )
    return 1 if failed or not lines else 0


if __name__ == "__main__":
    sys.exit(main())

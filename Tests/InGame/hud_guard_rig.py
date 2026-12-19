"""A whisper with a GPS from Terminal Comms while a mod hook takes every chat line (SE-2884).

Runs on chat_rig.py's setup: a Magnetar server with DirectTransport, a headless
Pulsar client with Better Terminal from RIG_BT and the ChatProbe test plugin,
and a sebot NPC as the whisper's recipient. Linux only.

Checks:
- ChatProbe's guard takes every chat line, as Build Vision does while its menu
  is open. The whisper still reaches the NPC once, and the input clears without
  the mod notice.
- Text that a mod really handles ("Are you open?") still gets the notice.
- With Build Vision and Rich HUD Master as client mods (their workshop folders
  next to the game's, ids in RIG_MODS): the character leaves the respawn pod,
  holding Ctrl on the pod opens Build Vision's peek, Ctrl+Enter opens Comms
  over it, the menu stays open, and the whisper still reaches the NPC. This is
  the live report's sequence.

Environment: as chat_rig.py, plus RIG_SEBOT (required) and RIG_MODS
(comma-separated workshop ids, default Rich HUD Master and Build Vision; empty
to skip the Build Vision check).

    uv run --with httpx python hud_guard_rig.py [--evidence DIR]
"""

from __future__ import annotations

import argparse
import os
import subprocess
import sys
import time
from pathlib import Path

import chat_rig as rig
from chat_rig import check, probe, wait_probe
from comms_rig import Client, private, wait

# The test world runs in experimental mode, a client that doesn't is refused
rig.CLIENT_CFG["ExperimentalMode"] = "True"

NPC = "Lazy Brooks"
NPC_PORT = rig.REMOTE_PORT + 1
NOTICE = "A mod handled this text. Press Up to recall it."
WHISPER = (
    "I'm next to your ship, already assigned to you: GPS:Viktor #1:{}:-20:30:#FF75C9F1:"
)
MODS = [m for m in os.environ.get("RIG_MODS", "1965654081,1697184408").split(",") if m]


def enable_client_mods() -> None:
    profile = rig.PULSAR / "Legacy" / "Profiles" / "Current.xml"
    mods = "".join(f"<unsignedLong>{m}</unsignedLong>" for m in MODS)
    rig.sub(profile, r"<Mods />", f"<Mods>{mods}</Mods>")


def start_npc() -> subprocess.Popen:
    log = (rig.ROOT / "sebot.log").open("w")
    return subprocess.Popen(
        [
            os.environ["RIG_SEBOT"],
            "pilot",
            "--connect",
            f"127.0.0.1:{rig.SERVER_PORT}",
            "--client-id",
            str(rig.CLIENT_ID + 1),
            "--client-name",
            NPC,
            "--port",
            str(NPC_PORT),
        ],
        stdout=log,
        stderr=subprocess.STDOUT,
    )


def npc_lines() -> list[tuple[str, str]]:
    with Client(f"http://127.0.0.1:{NPC_PORT}") as npc:
        return [
            (row["text"], row["channel"])
            for row in npc.read("bot/chat")["lines"]
            if row["authorId"] == rig.CLIENT_ID
        ]


def open_comms(client: Client) -> None:
    client.press("Enter", "LeftControl")
    wait(lambda: client.control("BetterChatPlayers"), "Ctrl+Enter did not open Comms")
    wait(
        lambda: any(
            row["cells"][0] == NPC and row["cells"][-1] != "Offline"
            for row in client.control("BetterChatPlayers")["properties"]["rows"]
        ),
        "NPC missing from Comms",
        timeout=60,
    )
    private(client, NPC)


def whisper(client: Client, chat: rig.Chat, name: str, text: str) -> None:
    """Sends the text to the NPC and checks that it arrives once, with no notice."""
    before = int(probe("handled"))
    client.type_draft(text)
    client.press("Enter")
    time.sleep(0.5)
    feedback = client.control("BetterChatDraftFeedback")
    notice = feedback and feedback["properties"].get("text")
    chat.shot(name)
    calls = int(probe("handled")) - before
    try:
        wait(lambda: (text, "Private") in npc_lines(), "no delivery", timeout=10)
    except AssertionError:
        pass
    time.sleep(1)  # a duplicate would arrive by now
    lines = npc_lines()
    check(
        f"{name}: the whisper reaches the NPC once, with no notice",
        lines.count((text, "Private")) == 1 and not notice and client.draft() == "",
        f"{notice=}, draft={client.draft()!r}, delivered={lines.count((text, 'Private'))}, {calls=}",
    )


def guard_checks(client: Client, chat: rig.Chat) -> None:
    probe("guard on")
    open_comms(client)
    whisper(client, chat, "guard", WHISPER.format(1))
    probe("guard off")
    # PR 40's mod input: a hook that takes this text only, so it is handled.
    rig.intercepted_draft(client, "Private", chat)
    client.press("A", "LeftControl")
    client.press("Delete")
    client.gameplay()


def leave_seat(api) -> None:
    # The character spawns in the respawn pod; Build Vision peeks only on foot
    deadline = time.monotonic() + 30
    while api.get_character().get("state") == "sitting":
        if time.monotonic() > deadline:
            raise TimeoutError("The character did not leave the seat")
        api.set_input_state(keys=["F"])
        time.sleep(0.5)
        api.clear_input_state()
        time.sleep(1)


def build_vision_check(api, client: Client, chat: rig.Chat) -> None:
    leave_seat(api)
    # Build Vision peeks only at terminal blocks: aim at the respawn pod
    block = api.find_nearby_blocks("Cockpit", max_distance=200, limit=1)[0]
    if block["distance"] > 6:
        me = api.get_character()["position"]
        # Stop 4 m short of the block, on the line from the character
        d = sum((a - b) ** 2 for a, b in zip(block["worldPosition"], me)) ** 0.5
        stop = [b + (a - b) * 4 / d for a, b in zip(me, block["worldPosition"])]
        api.character_move_to(*stop, speed="fly", timeout=120)
    api.character_look_at(*block["worldPosition"], tolerance=1)
    client.gameplay()
    api.set_input_state(keys=["LeftControl"])
    peek = wait_probe("buildvision", lambda s: s == "True", timeout=5)
    chat.shot("bv-peek")
    api.set_input_state(keys=["LeftControl", "Enter"])
    time.sleep(0.5)
    api.clear_input_state()
    wait(lambda: client.control("BetterChatPlayers"), "Ctrl+Enter did not open Comms")
    private(client, NPC)
    stuck = probe("buildvision")
    check(
        "Build Vision's menu opens on Ctrl and stays open under Comms",
        peek == "True" and stuck == "True",
        f"{peek=}, {stuck=}, block {block['subtype']} at {block['distance']:.1f} m",
    )
    whisper(client, chat, "build-vision", WHISPER.format(2))


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()

    rig.stop(rig.APPDATA / "game.pid", rig.APPDATA)
    rig.stop(rig.DS / "server.pid", rig.DS_CONFIG)
    rig.prepare_server()
    rig.prepare_client("bt")
    if MODS:
        enable_client_mods()
    npc = None
    try:
        rig.start_server()
        api = rig.start_client()
        npc = start_npc()
        chat = rig.Chat(api, "bt", args.evidence)
        setup = probe("setup", timeout=30)
        check("setup", setup.startswith("faction"), setup)
        with Client(api.base_url) as client:
            client.gameplay()
            guard_checks(client, chat)
            if MODS:
                build_vision_check(api, client, chat)
    except Exception as error:  # noqa: BLE001
        check("rig", False, f"{type(error).__name__}: {error}")
    finally:
        if npc:
            npc.terminate()
            npc.wait(timeout=10)
        rig.stop(rig.APPDATA / "game.pid", rig.APPDATA, timeout=30)
        rig.stop(rig.DS / "server.pid", rig.DS_CONFIG)
    passed = sum(ok for _, ok, _ in rig.results)
    print(
        f"RESULT {'PASS' if passed == len(rig.results) else 'FAIL'} {passed}/{len(rig.results)} checks",
        flush=True,
    )
    return 0 if passed == len(rig.results) else 1


if __name__ == "__main__":
    sys.exit(main())

"""Check the avatar of a sender Steam shows its gray "?" for, like a sebot NPC (SE-2102).

Drive one Better Terminal client that has the AvatarProbe plugin of this folder
loaded and a world open. The probe stands in for Steam and adds a Global message
from "Taxi1". The rig opens enhanced Comms, saves a screenshot and reports
which tile Taxi1's message got: BetterChatInitialsTile passes,
BetterChatSteamAvatar (Steam's "?") fails. Put se_remote.py from Remote's
se-remote skill on PYTHONPATH and SE_REMOTE_URL to the client's Remote API.

    python3 Tests/InGame/avatar_rig.py SCREENSHOT.png
"""

import sys
import time
from pathlib import Path

from comms_rig import Client, wait


def taxi_tile(client):
    """The avatar tile next to Taxi1's message, or None while it isn't drawn"""
    controls = client.controls()
    for index, node in enumerate(controls):
        if node["visible"] and node.get("properties", {}).get("text") == "Taxi1":
            tiles = [
                other["name"]
                for other in controls[max(0, index - 12) : index + 12]
                if other["name"] in ("BetterChatInitialsTile", "BetterChatSteamAvatar")
            ]
            return tiles[0] if tiles else None
    return None


def main(screenshot):
    client = Client()
    client.gameplay()
    client.enhanced()
    try:
        tile = wait(lambda: taxi_tile(client), "No avatar tile next to Taxi1", 60)
    finally:
        time.sleep(2)  # generated textures reach the render thread asynchronously
        Path(screenshot).write_bytes(client.screenshot_bytes())
    print(f"Taxi1 avatar tile: {tile}")
    print(
        "PASS initials"
        if tile == "BetterChatInitialsTile"
        else "FAIL Steam's placeholder"
    )
    client.gameplay()
    return tile == "BetterChatInitialsTile"


if __name__ == "__main__":
    sys.exit(0 if main(sys.argv[1]) else 1)

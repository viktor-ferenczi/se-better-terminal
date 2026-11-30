"""Check the GPS sharing rules of enhanced Comms: Allow, Deny and Confirm.

Drive one Better Terminal client with a world open. The rig sets the rule of
Global chat to each of the three options and sends a message with GPS
coordinates through enhanced Comms, then with Confirm through the HUD chat.
With --faction it repeats the Comms checks in Faction chat, which needs the
character to be in a faction. It restores the default rules at the end.
Put se_remote.py from Remote's se-remote skill on PYTHONPATH and SE_REMOTE_URL
to the client's Remote API.

    python3 Tests/InGame/gps_rig.py [--faction] [--evidence FOLDER]
"""

import argparse
import sys
import time
from datetime import datetime, timezone
from pathlib import Path

from comms_rig import Client, pick, wait

ALLOW, DENY, CONFIRM = 0, 1, 2
DIALOG = "MyGuiScreenMessageBox"


def rules(client, **values):
    """Set the rules in Comms settings, like rules(client, CommsGlobalGps=DENY)"""
    client.click("Comms settings")
    wait(lambda: client.control("CommsGlobalGps"), "Comms settings have no GPS rule for Global")
    assert client.control("CommsFactionGps"), "Comms settings have no GPS rule for Faction"
    for name, value in values.items():
        client.set(name, value)
    client.click("Save settings")
    wait(lambda: client.control("BetterChatDraft"), "Comms settings did not return to the composer")


def shot(client, evidence, name):
    if evidence:
        time.sleep(1)
        (evidence / name).write_bytes(client.screenshot_bytes())


def answer(client, text):
    client.click(text)
    wait(lambda: client.screen() != DIALOG, f"{text} did not close the confirmation")


def check_comms(client, channel, setting, stamp, evidence):
    pick(client, channel)

    rules(client, **{setting: CONFIRM})
    refused = f"GPS:{channel}No{stamp}:1:2:3:"
    client.type_draft(refused)
    client.press("Enter")
    wait(lambda: client.screen() == DIALOG, f"Confirm did not ask in {channel}")
    shot(client, evidence, f"confirm-{channel.lower()}.png")
    answer(client, "No")
    assert not client.observe(refused), "No still sent the message"
    assert client.draft() == refused, "No lost the draft"
    client.press("Enter")
    wait(lambda: client.screen() == DIALOG, f"Confirm did not ask again in {channel}")
    answer(client, "Yes")
    wait(lambda: client.observe(refused), "Yes did not send the message")
    print(f"PASS {channel} Confirm: No keeps the draft, Yes sends")

    rules(client, **{setting: DENY})
    denied = f"GPS:{channel}Deny{stamp}:1:2:3:"
    client.type_draft(denied)
    client.press("Enter")
    time.sleep(1)
    assert client.screen() != DIALOG, "Deny asked for confirmation"
    assert not client.observe(denied), "Deny sent the message"
    assert client.label(
        f"{channel} GPS sharing is off. Remove the coordinates or choose another conversation."
    ), "Deny shows no warning"
    shot(client, evidence, f"deny-{channel.lower()}.png")
    print(f"PASS {channel} Deny: blocked with a warning")

    rules(client, **{setting: ALLOW})
    client.press("Enter")
    wait(lambda: client.observe(denied), "Allow did not send the message")
    assert client.screen() != DIALOG, "Allow asked for confirmation"
    print(f"PASS {channel} Allow: sent without asking")


def check_hud(client, stamp):
    rules(client, CommsGlobalGps=CONFIRM)
    client.gameplay()
    client.press("Enter", "LeftShift")
    wait(lambda: client.screen() == "MyGuiScreenChat", "The HUD shortcut did not open native chat")
    message = f"/g GPS:Hud{stamp}:1:2:3:"
    client.type_draft(message)
    client.press("Enter")
    wait(lambda: client.screen() == DIALOG, "Confirm did not ask in the HUD chat")
    answer(client, "Yes")
    wait(lambda: client.observe(message) or client.observe(message[3:]), "Yes did not send from the HUD chat")
    print("PASS HUD chat Confirm: Yes sends")
    client.gameplay()
    client.enhanced()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--faction", action="store_true")
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()
    if args.evidence:
        args.evidence.mkdir(parents=True, exist_ok=True)
    stamp = datetime.now(timezone.utc).strftime("%H%M%S")
    client = Client()
    client.gameplay()
    client.enhanced()
    try:
        client.click("Comms settings")
        wait(lambda: client.control("CommsGlobalGps"), "Comms settings have no GPS rule for Global")
        shot(client, args.evidence, "settings.png")
        client.click("Cancel")
        wait(lambda: client.control("BetterChatDraft"), "Cancel did not return to the composer")
        check_comms(client, "Global", "CommsGlobalGps", stamp, args.evidence)
        if args.faction:
            check_comms(client, "Faction", "CommsFactionGps", stamp, args.evidence)
        check_hud(client, stamp)
    finally:
        if client.screen() == DIALOG:
            client.click("No")
        if client.control("BetterChatDraft"):
            rules(client, CommsGlobalGps=DENY, CommsFactionGps=CONFIRM)
        client.gameplay()
    print("PASS GPS sharing rules")


if __name__ == "__main__":
    sys.exit(main())

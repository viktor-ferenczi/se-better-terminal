"""Check the GPS sharing rules of enhanced Comms: Allow, Deny and Confirm.

Drive one Better Terminal client with a world open; an offline world is
enough. The rig sets the rule of Global chat to each of the three options and
sends a message with GPS coordinates through enhanced Comms, then checks
Confirm and Deny through the HUD chat and through the stock terminal chat,
whose hidden controls stay on the Comms page. With --faction it repeats the
Comms checks in Faction chat, which needs the character to be in a faction.
It restores the default rules at the end.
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
    wait(
        lambda: client.control("CommsGlobalGps"),
        "Comms settings have no GPS rule for Global",
    )
    assert client.control(
        "CommsFactionGps"
    ), "Comms settings have no GPS rule for Faction"
    for name, value in values.items():
        client.set(name, value)
    client.click("Save settings")
    wait(
        lambda: client.control("BetterChatDraft"),
        "Comms settings did not return to the composer",
    )


def shot(client, evidence, name):
    if evidence:
        time.sleep(1)
        (evidence / name).write_bytes(client.screenshot_bytes())


def answer(client, text):
    client.click(text)
    wait(lambda: client.screen() != DIALOG, f"{text} did not close the confirmation")


def sent(client, message):
    """Whether the message went out: the multiplayer log, or the HUD chat of an offline client"""
    log = client.read("chat/messages")
    return any(row["Text"] == message for row in log["messages"]) or any(
        row["text"] == message for row in log["hud"]
    )


def check_comms(client, channel, setting, stamp, evidence):
    pick(client, channel)

    rules(client, **{setting: CONFIRM})
    refused = f"GPS:{channel}No{stamp}:1:2:3:"
    client.type_draft(refused)
    client.press("Enter")
    wait(lambda: client.screen() == DIALOG, f"Confirm did not ask in {channel}")
    shot(client, evidence, f"confirm-{channel.lower()}.png")
    answer(client, "No")
    assert not sent(client, refused), "No still sent the message"
    assert client.draft() == refused, "No lost the draft"
    client.press("Enter")
    wait(lambda: client.screen() == DIALOG, f"Confirm did not ask again in {channel}")
    answer(client, "Yes")
    wait(lambda: sent(client, refused), "Yes did not send the message")
    print(f"PASS {channel} Confirm: No keeps the draft, Yes sends")

    # Close to the 200 character limit, to see that the dialog has room for it
    longest = (
        f"Meet at GPS:{channel} Landing Pad {stamp}:-123456.78:234567.89:-345678.9:#FF75C9F1: then"
        " haul the ore to GPS:Beta Refinery Dock:1234567.12:-2345678.23:3456789.34: before the"
        " next restart, bring ice"
    )
    assert 190 <= len(longest) <= 200
    client.type_draft(longest)
    client.press("Enter")
    wait(
        lambda: client.screen() == DIALOG, "Confirm did not ask about the long message"
    )
    shot(client, evidence, f"confirm-long-{channel.lower()}.png")
    answer(client, "Yes")
    wait(lambda: sent(client, longest), "Yes did not send the long message")

    rules(client, **{setting: DENY})
    denied = f"GPS:{channel}Deny{stamp}:1:2:3:"
    client.type_draft(denied)
    client.press("Enter")
    time.sleep(1)
    assert client.screen() != DIALOG, "Deny asked for confirmation"
    assert not sent(client, denied), "Deny sent the message"
    assert client.label(
        f"{channel} GPS sharing is off. Remove the coordinates or choose another conversation."
    ), "Deny shows no warning"
    shot(client, evidence, f"deny-{channel.lower()}.png")
    print(f"PASS {channel} Deny: blocked with a warning")

    rules(client, **{setting: ALLOW})
    client.press("Enter")
    wait(lambda: sent(client, denied), "Allow did not send the message")
    assert client.screen() != DIALOG, "Allow asked for confirmation"
    print(f"PASS {channel} Allow: sent without asking")


def warned(client, channel, after):
    """Whether the HUD showed the Deny warning after that notification sequence"""
    text = f"{channel} GPS sharing is off. Remove the coordinates or choose another conversation."
    return any(
        row["text"] == text
        for row in client.read(f"hud/notifications?after={after}")["notifications"]
    )


def last_notification(client):
    return max(
        (row["sequence"] for row in client.read("hud/notifications")["notifications"]),
        default=0,
    )


def hud_chat(client, message):
    client.gameplay()
    client.press("Enter", "LeftShift")
    wait(
        lambda: client.screen() == "MyGuiScreenChat",
        "The HUD shortcut did not open native chat",
    )
    # Text queued right after the chat box opens is sometimes dropped, so type again while it is empty.
    for _ in range(3):
        client.write("input/state", {"mode": "enqueue", "text": message})
        try:
            wait(lambda: client.draft() == message, "", timeout=3)
            break
        except AssertionError:
            assert (
                not client.draft()
            ), f"HUD chat has {client.draft()!r} instead of {message!r}"
            print("NOTE the HUD chat dropped the typed text, typing it again")
    else:
        raise AssertionError(f"Draft {message!r} did not reach the HUD chat")
    client.press("Enter")


def check_hud(client, stamp, evidence):
    # Offline the HUD chat lists a "/g text" line both as typed and as sent.
    rules(client, CommsGlobalGps=CONFIRM)
    message = f"/g GPS:Hud{stamp}:1:2:3:"
    hud_chat(client, message)
    wait(lambda: client.screen() == DIALOG, "Confirm did not ask in the HUD chat")
    shot(client, evidence, "confirm-hud.png")
    answer(client, "No")
    assert (
        client.screen() == "MyGuiScreenChat" and client.draft() == message
    ), "No lost the HUD draft"
    assert not sent(client, message[3:]), "No still sent the HUD message"
    client.press("Enter")
    wait(lambda: client.screen() == DIALOG, "Confirm did not ask again in the HUD chat")
    answer(client, "Yes")
    wait(lambda: sent(client, message[3:]), "Yes did not send from the HUD chat")
    print("PASS HUD chat Confirm: No keeps the draft, Yes sends")

    client.enhanced()
    rules(client, CommsGlobalGps=DENY)
    denied = f"GPS:HudDeny{stamp}:1:2:3:"
    before = last_notification(client)
    hud_chat(client, denied)
    wait(
        lambda: warned(client, "Global", before),
        "Deny shows no warning in the HUD chat",
    )
    assert client.screen() != DIALOG, "Deny asked for confirmation in the HUD chat"
    assert not sent(client, denied), "Deny sent the HUD message"
    shot(client, evidence, "deny-hud.png")
    print("PASS HUD chat Deny: blocked with a warning")
    client.gameplay()
    client.enhanced()


def stock_send(client, message):
    client.set("Chatbox", message)
    client.write("input/control/click", {"control": "SendButton"})


def check_stock_terminal(client, stamp):
    """The stock composer is hidden on the enhanced Comms page, but other code can still send through it"""
    pick(client, "Global")
    rules(client, CommsGlobalGps=CONFIRM)
    message = f"GPS:Stock{stamp}:1:2:3:"
    stock_send(client, message)
    wait(
        lambda: client.screen() == DIALOG,
        "Confirm did not ask in the stock terminal chat",
    )
    answer(client, "No")
    assert not sent(client, message), "No still sent the stock terminal message"
    stock_send(client, message)
    wait(
        lambda: client.screen() == DIALOG,
        "Confirm did not ask again in the stock terminal chat",
    )
    answer(client, "Yes")
    wait(lambda: sent(client, message), "Yes did not send from the stock terminal chat")
    print("PASS Stock terminal chat Confirm: No blocks, Yes sends")

    rules(client, CommsGlobalGps=DENY)
    denied = f"GPS:StockDeny{stamp}:1:2:3:"
    before = last_notification(client)
    stock_send(client, denied)
    wait(
        lambda: warned(client, "Global", before),
        "Deny shows no warning in the stock terminal chat",
    )
    assert (
        client.screen() != DIALOG
    ), "Deny asked for confirmation in the stock terminal chat"
    assert not sent(client, denied), "Deny sent the stock terminal message"
    print("PASS Stock terminal chat Deny: blocked with a warning")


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
        wait(
            lambda: client.control("CommsGlobalGps"),
            "Comms settings have no GPS rule for Global",
        )
        shot(client, args.evidence, "settings.png")
        client.click("Cancel")
        wait(
            lambda: client.control("BetterChatDraft"),
            "Cancel did not return to the composer",
        )
        check_comms(client, "Global", "CommsGlobalGps", stamp, args.evidence)
        if args.faction:
            check_comms(client, "Faction", "CommsFactionGps", stamp, args.evidence)
        check_stock_terminal(client, stamp)
        check_hud(client, stamp, args.evidence)
    finally:
        if client.screen() == DIALOG:
            client.click("No")
        if client.control("BetterChatDraft"):
            rules(client, CommsGlobalGps=CONFIRM, CommsFactionGps=CONFIRM)
        client.gameplay()
    print("PASS GPS sharing rules")


if __name__ == "__main__":
    sys.exit(main())

"""Exercise the integrated Comms feature with one Better Terminal and two stock clients.

Start all three in the same isolated dedicated server. The first stock client
and the plugin client must be in the same faction, and the second stock client
must be outside it. Pass each client's Remote port and the plugin resolution.
Put se_remote.py from Remote's se-remote skill on PYTHONPATH.
"""

import argparse
from datetime import datetime, timezone
from pathlib import Path
import time

from httpx import HTTPStatusError
from se_remote import RemoteAPI


def wait(predicate, description, timeout=10):
    until = time.monotonic() + timeout
    while time.monotonic() < until:
        result = predicate()
        if result:
            return result
        time.sleep(0.2)
    raise AssertionError(description)


def flatten(controls):
    for control in controls:
        yield control
        yield from flatten(control.get("children", []))


class Client(RemoteAPI):
    def read(self, path):
        return self._get("/v1/" + path)

    def write(self, path, body):
        return self._post("/v1/" + path, body)

    def press(self, key, *modifiers):
        self.key(key, list(modifiers), hold_frames=3)
        time.sleep(0.3)

    def screen(self):
        return self.read("ui/screens/focused")["type"]

    def controls(self):
        focused = self.read("ui/screens/focused")
        if focused["type"] != "MyGuiScreenTerminal":
            return list(flatten(focused.get("controls", [])))
        for _ in range(3):
            screen = next(
                (item for item in self.read("ui/screens") if item["hasFocus"]), None
            )
            if screen is None or screen["type"] != "MyGuiScreenTerminal":
                return []
            try:
                return list(
                    flatten(self.read(f"ui/screens/{screen['index']}/controls?depth=8"))
                )
            except HTTPStatusError as error:
                if error.response.status_code != 404:
                    raise
        return []

    def control(self, name):
        return next(
            (
                node
                for node in self.controls()
                if node["name"] == name and node["visible"]
            ),
            None,
        )

    def label(self, text):
        return any(
            node["visible"] and node.get("properties", {}).get("text") == text
            for node in self.controls()
        )

    def set(self, name, value):
        self.write("input/control/set", {"control": name, "value": value})
        time.sleep(0.25)

    def click(self, text):
        self.write("input/control/click", {"text": text})
        time.sleep(0.25)

    def type_draft(self, value):
        self.write("input/state", {"mode": "enqueue", "text": value})
        wait(lambda: self.draft() == value, f"Draft {value!r} did not reach focus")

    def draft(self):
        return (
            (self.read("ui/focus").get("control") or {})
            .get("properties", {})
            .get("text")
        )

    def gameplay(self):
        for _ in range(3):
            if self.screen() == "MyGuiScreenGamePlay":
                return
            self.press("Escape")
        assert self.screen() == "MyGuiScreenGamePlay"

    def terminal(self):
        self.press("K")
        wait(lambda: self.screen() == "MyGuiScreenTerminal", "K did not open Terminal")

    def enhanced(self):
        self.terminal()
        self.set("TerminalTabs", 5)
        wait(
            lambda: self.control("BetterChatDraft"),
            "Terminal did not open enhanced Comms",
        )

    def observe(self, message):
        return [
            row
            for row in self.read("chat/messages")["messages"]
            if row["Text"] == message
        ]

    def send(self, message, channel="Global", target=0):
        self.write(
            "chat/messages", {"text": message, "channel": channel, "targetId": target}
        )

    def received(self, message, channel, target=0):
        rows = wait(
            lambda: self.observe(message), f"No {channel} delivery for {message!r}"
        )
        assert len(rows) == 1 and (rows[0]["Channel"], rows[0]["TargetId"]) == (
            channel,
            target,
        )


def settings_checkbox(client, size, value, expected=True):
    client.gameplay()
    client.press("OemQuestion", "LeftControl", "LeftAlt")
    wait(
        lambda: client.screen() == "ConfigurePlugin",
        "Pulsar configure screen did not open",
    )
    table = next(
        node for node in client.controls() if node["type"] == "MyGuiControlTable"
    )
    row = next(
        row
        for row in table["properties"]["rows"]
        if row["cells"][0] == "Better Terminal"
    )
    client.write("input/control/click", {"control": table["name"], "row": row["index"]})
    wait(
        lambda: client.screen() == "SettingsScreen",
        "Better Terminal settings did not open",
    )

    def vertical_center(node):
        return node["topLeft"]["y"] + node["size"]["y"] / 2

    def checkbox(text):
        controls = client.controls()
        label = next(
            (
                node
                for node in controls
                if node.get("properties", {}).get("text") == text
            ),
            None,
        )
        if label is None:
            return None
        return min(
            (node for node in controls if node["type"] == "MyGuiControlCheckbox"),
            key=lambda node: abs(vertical_center(node) - vertical_center(label)),
        )

    box = checkbox("Enhanced Comms")
    assert box, "Enhanced Comms checkbox is missing"
    contracts = checkbox("Enable enhanced Contracts")
    if value is None:
        assert (
            box["properties"]["isChecked"] == expected
        ), "Saved or fresh checkbox state differs"
    elif box["properties"]["isChecked"] != value:
        width, height = size
        safe = height * 4 / 3
        x = (width - safe) / 2 + (box["topLeft"]["x"] + box["size"]["x"] / 2) * safe
        y = vertical_center(box) * height
        client.write("input/click", {"x": round(x), "y": round(y)})
        wait(
            lambda: next(node for node in client.controls() if node["id"] == box["id"])[
                "properties"
            ]["isChecked"]
            == value,
            "Enhanced Comms checkbox did not toggle",
        )
    if contracts is not None:
        assert (
            checkbox("Enable enhanced Contracts")["properties"]["isChecked"]
            == contracts["properties"]["isChecked"]
        )
    client.gameplay()


def pick(client, channel):
    client.set("BetterChatAudiences", int(channel == "Faction"))
    wait(
        lambda: any(
            (node.get("properties", {}).get("text") or "").startswith(
                "Send to " + channel
            )
            for node in client.controls()
        ),
        f"{channel} was not selected",
    )


def private(client, name):
    control = client.control("BetterChatPlayers")
    row = next(
        row
        for row in control["properties"]["rows"]
        if row["cells"][0] == name and row["cells"][-1] != "Offline"
    )
    client.set("BetterChatPlayers", row["index"])
    wait(
        lambda: client.label(f"Send to {name} · Private"),
        "Private composer lost its recipient",
    )


def visual_case(client, kind, text):
    ordered = [
        (node["name"], node.get("properties", {}).get("text"))
        for node in client.controls()
        if node["visible"]
        and (
            node["name"] in {"BetterChatDate", "BetterChatUnreadLabel"}
            or node["type"] == "SelectableMessage"
        )
    ]
    index = ordered.index(("BetterChatMessage", text))
    expected = (
        ("BetterChatDate", "Today")
        if kind == "merged"
        else ("BetterChatUnreadLabel", "Unread")
    )
    assert ordered[index - 1] == expected, ordered


def check_existing_terminal(client):
    client.gameplay()
    client.terminal()
    client.set("TerminalTabs", 1)
    wait(
        lambda: {"PageControlPanel", "ModeSelector", "ShowDefaultNames"}
        <= {node["name"] for node in client.controls()},
        "Better Terminal's existing Control Panel controls are missing",
    )
    client.gameplay()


def check_stock_comms(plugin, peer, stamp, evidence):
    plugin.gameplay()
    plugin.terminal()
    plugin.set("TerminalTabs", 5)
    wait(
        lambda: plugin.control("Chatbox"),
        "Unchecking did not restore the stock Comms composer",
    )
    assert not plugin.control("BetterChatDraft")
    if evidence:
        (evidence / "stock-comms.png").write_bytes(plugin.screenshot_bytes())
    stock_terminal = f"GPS:StockTerminal{stamp}:4:5:6:#A0BACB:"
    plugin.set("Chatbox", stock_terminal)
    plugin.write("input/control/click", {"control": "SendButton"})
    peer.received(stock_terminal, "Global")
    time.sleep(1.05)
    plugin.gameplay()
    plugin.press("Enter")
    wait(
        lambda: plugin.screen() == "MyGuiScreenChat",
        "Unchecking did not restore stock Chat Screen",
    )
    stock_hud = f"GPS:StockHud{stamp}:7:8:9:#A0BACB:"
    plugin.type_draft(stock_hud)
    plugin.press("Enter")
    peer.received(stock_hud, "Global")


def run(plugin, peer, outsider, size, own_name, peer_name, evidence):
    stamp = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S")
    own = plugin.read("character/faction")
    other = peer.read("character/faction")
    faction = next(row["factionId"] for row in own["factions"] if row["member"])
    assert any(
        row["factionId"] == faction and row["member"] for row in other["factions"]
    )
    assert not any(
        row["factionId"] == faction and row["member"]
        for row in outsider.read("character/faction")["factions"]
    )

    settings_checkbox(plugin, size, None)
    check_existing_terminal(plugin)
    plugin.enhanced()
    plugin.click("Comms settings")
    plugin.set("CommsOpeningView", 1)
    plugin.set("CommsSendShortcut", 0)
    plugin.set("CommsGlobalGps", 1)
    plugin.set("CommsFactionGps", 2)
    plugin.set("Compact transcript", False)
    plugin.click("Save settings")
    wait(
        lambda: plugin.control("BetterChatDraft"),
        "Comms settings did not return to the composer",
    )
    pick(plugin, "Global")
    global_message = f"{stamp} integrated Global delivery"
    plugin.type_draft(global_message)
    plugin.press("Enter")
    peer.received(global_message, "Global")
    outsider.received(global_message, "Global")
    directed = f"{stamp} integrated first private"
    peer.send(directed, "Private", own["identityId"])
    plugin.received(directed, "Private", own["identityId"])
    private(plugin, peer_name)
    visual_case(plugin, "merged", directed)
    assert not plugin.control("BetterChatUnreadLabel")
    pick(plugin, "Global")
    second = f"{stamp} integrated second private"
    peer.send(second, "Private", own["identityId"])
    plugin.received(second, "Private", own["identityId"])
    private(plugin, peer_name)
    visual_case(plugin, "standalone", second)
    if evidence:
        (evidence / "enhanced-private.png").write_bytes(plugin.screenshot_bytes())
    reply = f"{stamp} integrated private reply"
    plugin.type_draft(reply)
    plugin.press("Enter")
    peer.received(reply, "Private", other["identityId"])
    assert not outsider.observe(reply)
    wait(
        lambda: not plugin.control("BetterChatUnreadLabel"),
        "Confirmed reply left a stale marker",
    )

    plugin.press("F", "LeftControl")
    wait(lambda: plugin.control("BetterChatMessageSearch"), "Find did not open")
    for author in ("You", own_name):
        plugin.set("BetterChatAuthorFilter", author)
        wait(lambda: plugin.label("1 match"), f"Local author did not match {author}")
    plugin.write("input/control/click", {"control": "BetterChatCloseSearch"})
    pick(plugin, "Faction")
    faction_message = f"{stamp} integrated Faction delivery"
    plugin.type_draft(faction_message)
    plugin.press("Enter")
    peer.received(faction_message, "Faction", faction)
    assert not outsider.observe(faction_message)

    plugin.gameplay()
    plugin.press("Enter", "LeftShift")
    wait(
        lambda: plugin.screen() == "MyGuiScreenChat",
        "Enhanced HUD shortcut did not open native chat",
    )
    blocked = f"GPS:Enhanced{stamp}:1:2:3:#A0BACB:"
    plugin.type_draft(blocked)
    plugin.press("Enter")
    assert plugin.draft() == blocked and not peer.observe(blocked)
    plugin.gameplay()

    settings_checkbox(plugin, size, False)
    check_stock_comms(plugin, peer, stamp, evidence)
    check_existing_terminal(plugin)
    settings_checkbox(plugin, size, True)
    plugin.enhanced()
    assert plugin.control("BetterChatDraft")
    plugin.gameplay()
    print(
        "PASS enhanced default, live native channels and audience boundaries, both unread styles, aliases, "
        "GPS, stock Comms restoration, re-enable, and existing Control Panel",
        flush=True,
    )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for role in ("plugin", "peer", "outsider"):
        parser.add_argument(f"--{role}-port", type=int, required=True)
    parser.add_argument("--size", default="1360x900")
    parser.add_argument("--own-name", required=True)
    parser.add_argument("--peer-name", required=True)
    parser.add_argument("--evidence", type=Path)
    parser.add_argument(
        "--disabled-start",
        action="store_true",
        help="Check the stock routes after restarting with the saved Enhanced Comms setting off",
    )
    args = parser.parse_args()
    if args.evidence:
        args.evidence.mkdir(parents=True, exist_ok=True)
    clients = [
        Client(f"http://127.0.0.1:{port}")
        for port in (args.plugin_port, args.peer_port, args.outsider_port)
    ]
    for client in clients:
        client.wait_for_state(ready=True, max_wait=90)
    size = tuple(map(int, args.size.split("x")))
    if args.disabled_start:
        plugin, peer, _ = clients
        settings_checkbox(plugin, size, None, expected=False)
        check_stock_comms(
            plugin,
            peer,
            datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S"),
            args.evidence,
        )
        settings_checkbox(plugin, size, True)
        plugin.enhanced()
        plugin.gameplay()
        print(
            "PASS disabled choice survived restart, both routes were stock, and re-enable worked",
            flush=True,
        )
    else:
        run(*clients, size, args.own_name, args.peer_name, args.evidence)


if __name__ == "__main__":
    main()

"""Side Chat against a dedicated server, and the stock chat for comparison (SE-2259).

Starts a Magnetar server with DirectTransport and one headless Pulsar client
with Remote, DirectTransport, the ChatProbe test plugin and, in the `bt` mode,
Better Terminal compiled from a working copy. The `vanilla` mode leaves Better
Terminal out and runs the same steps on the stock HUD chat. Linux only.

Checks, by the support ticket they cover:
- DIS-0145: a wrapped message under a name with the platform icon shows its
  last line whole.
- DIS-0129: a message a mod shows on the HUD only is in every Side Chat tab.
- SE-2550: a scripted message the server sends, as relayed chat arrives,
  stays out of Faction and Nearby unless the "Server messages in every tab"
  option is on. Global chat stays out of Faction, and Faction chat out of Global.
- DIS-0135: mods see the chat input as open (Text HUD API's F2 needs that).
- DIS-0131: Up and Down recall the messages sent before.
- DIS-0136: a server command sent from the Faction tab has its replies right
  below it there, and not in Global.
- Side Chat stays open after a send to Global or Faction, as it does for a whisper.
- Server (Magnetar) and mod (MessageEntered) commands work from Nearby and a
  whisper conversation and answer there, not in Global.
- A whisper conversation shows no unrelated server or mod message.
- `/f` and `/g` switch the tab and send their message to that channel only, and
  `/w` with an unknown name sends nothing. With RIG_SEBOT, `/w` whispers to the NPC.
- DIS-0130: after Enter on an empty input the HUD transcript stays up, fades
  out after the (shortened) fade-out time and comes back with a new message.
  Escape hides it at once.

Environment: RIG_ROOT (scratch folder), RIG_SRC (holds remote/ and dt/),
RIG_BT (the Better Terminal working copy), RIG_SLOT, RIG_NEW_INSTANCE
(new-pulsar-instance.sh), RIG_DS_CFG (a SpaceEngineers-Dedicated.cfg to start
from), optionally RIG_BIN64, RIG_DS64, RIG_MAGNETAR, RIG_PULSAR, RIG_GAME_CFG and
RIG_RESOLUTION (1280x720 by default). Set RIG_SEBOT to the sebot executable
to check Ctrl+Enter whispers against an NPC as well.

    uv run --with httpx python chat_rig.py bt|vanilla [--evidence DIR]
"""

from __future__ import annotations

import argparse
import os
import re
import shutil
import signal
import subprocess
import sys
import time
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

HOME = Path.home()
ROOT = Path(os.environ["RIG_ROOT"])
SRC = Path(os.environ["RIG_SRC"])
BT = Path(os.environ["RIG_BT"])
SLOT = int(os.environ["RIG_SLOT"])
DS64 = Path(
    os.environ.get(
        "RIG_DS64",
        HOME
        / ".steam/steam/steamapps/common/SpaceEngineersDedicatedServer/DedicatedServer64",
    )
)
BIN64 = Path(
    os.environ.get(
        "RIG_BIN64", HOME / ".steam/steam/steamapps/common/SpaceEngineers/Bin64"
    )
)
MAGNETAR = Path(os.environ.get("RIG_MAGNETAR", HOME / ".config/Magnetar"))
PULSAR_TEMPLATE = Path(os.environ.get("RIG_PULSAR", HOME / ".config/Pulsar"))
NEW_INSTANCE = Path(os.environ["RIG_NEW_INSTANCE"])
GAME_CFG = Path(
    os.environ.get("RIG_GAME_CFG", HOME / ".config/SpaceEngineers/SpaceEngineers.cfg")
)
DS_CFG = Path(os.environ["RIG_DS_CFG"])

SERVER_PORT = 28000 + 10 * SLOT
REMOTE_PORT = 25000 + 10 * SLOT
CLIENT_ID = 76561199500010000 + 10 * SLOT
CLIENT_NAME = "ChatTester"

DS = ROOT / "ds0"
DS_CONFIG = DS / "magnetar"
DS_DATA = DS / "data"
WORLD_NAME = "ChatTest"
WORLD = DS_DATA / "Saves" / WORLD_NAME
PULSAR = ROOT / "c0"
LAUNCHER = PULSAR / "ChatTestInterim.bin"
APPDATA = ROOT / "c0-data"
PROBE = ROOT / "probe"
PROBE_SRC = Path(__file__).resolve().parent / "ChatProbe"
PROBE_ID = "4E1B7A60-2C9D-4F83-B5E2-2259C0DE0002"
HUD_MESSAGE = "20 transfer requested"
# Global chat relayed by the server, as a Discord bridge posts it (SE-2550)
RELAYED_MESSAGE = "anyone selling ice near Mars?"
FACTION_MESSAGE = "faction only line"
# A Broadcast Controller's message from DIS-0145, long enough to wrap
BROADCAST_MESSAGE = "Enemy Destroyed, Resuming Patrol!"

sys.path.insert(0, str(SRC / "remote" / "skills" / "se-remote"))
from se_remote import RemoteAPI  # noqa: E402
from comms_rig import Client, pick, private, wait  # noqa: E402

results: list[tuple[str, bool, str]] = []


def check(name: str, ok: bool, detail: str) -> None:
    results.append((name, ok, detail))
    print(f"CHECK {'PASS' if ok else 'FAIL'} {name}: {detail}", flush=True)


# --- server --------------------------------------------------------------------


def sub(path: Path, pattern: str, repl: str, min_count: int = 1) -> None:
    text = path.read_text(encoding="utf-8-sig")
    text, count = re.subn(pattern, lambda _: repl, text, flags=re.S)
    assert count >= min_count, (path.name, pattern)
    path.write_text(text, encoding="utf-8")


def prepare_world() -> None:
    shutil.rmtree(WORLD, ignore_errors=True)
    WORLD.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(SRC / "remote" / "Worlds" / "RemoteAPITestSpace.zip") as z:
        z.extractall(WORLD.parent)
    (WORLD.parent / "RemoteAPITestSpace").rename(WORLD)
    (WORLD / "SANDBOX_0_0_0_.sbsB5").unlink()
    for name in ("Sandbox.sbc", "Sandbox_config.sbc"):
        path = WORLD / name
        sub(path, r"<OnlineMode>\w+</OnlineMode>", "<OnlineMode>PUBLIC</OnlineMode>")
        sub(
            path,
            r"<SessionName>.*?</SessionName>",
            f"<SessionName>{WORLD_NAME}</SessionName>",
        )
        # Trash removal takes the offline player's character, which the client joins into
        sub(path, r"<TrashRemovalEnabled>\w+", "<TrashRemovalEnabled>false", 0)
    sub(
        WORLD / "Sandbox.sbc",
        r"<ClientId>0</ClientId>\s*<SerialId>0</SerialId>\s*<HashedId>\d+</HashedId>",
        f"<ClientId>{CLIENT_ID}</ClientId><SerialId>0</SerialId>",
    )
    sub(
        WORLD / "Sandbox.sbc",
        r"<Connected>true</Connected>",
        "<Connected>false</Connected>",
    )


def register_source(sources: Path, name: str, folder: Path, file: str) -> None:
    tree = ET.parse(sources)
    local = tree.getroot().find("LocalPluginSources")
    if local is None:
        local = ET.SubElement(tree.getroot(), "LocalPluginSources")
    for plugin in local.findall("LocalPlugin"):
        # The same manifest in another folder (the template's own checkout)
        # has the same plugin Id, and Pulsar would load that one instead.
        if (
            plugin.findtext("Name")
            in (
                name,
                "linux-compat",
                "dotnet-compat",
                "bugfixes",
            )
            or plugin.findtext("File") == file
        ):
            local.remove(plugin)
    plugin = ET.SubElement(local, "LocalPlugin")
    for tag, value in (
        ("Name", name),
        ("Folder", str(folder)),
        ("File", file),
        ("Enabled", "true"),
    ):
        ET.SubElement(plugin, tag).text = value
    tree.write(sources, encoding="utf-8", xml_declaration=True)


def profile(github_ids, dev_ids) -> str:
    github = "".join(
        f"<GitHubPluginConfig><Id>{i}</Id></GitHubPluginConfig>" for i in github_ids
    )
    dev = "".join(
        f"<LocalFolderConfig><Id>{i}</Id><DebugBuild>false</DebugBuild></LocalFolderConfig>"
        for i in dev_ids
    )
    return (
        '<?xml version="1.0" encoding="utf-8"?>\n'
        '<Profile xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" '
        'xmlns:xsd="http://www.w3.org/2001/XMLSchema">'
        f"<Name>Current</Name><GitHub>{github}</GitHub><DevFolder>{dev}</DevFolder>"
        "<Local /><Mods /></Profile>\n"
    )


def prepare_server() -> None:
    prepare_world()
    if not (DS_CONFIG / "Sources").exists():
        DS_CONFIG.mkdir(parents=True, exist_ok=True)
        shutil.copytree(MAGNETAR / "Magnetar" / "Sources", DS_CONFIG / "Sources")
    register_source(
        DS_CONFIG / "Sources" / "sources.xml",
        "direct-transport",
        SRC / "dt",
        "DirectTransportServer.xml",
    )
    (DS_CONFIG / "Profiles").mkdir(exist_ok=True)
    (DS_CONFIG / "Profiles" / "Current.xml").write_text(
        profile([], ["direct-transport"]), encoding="utf-8"
    )

    text = DS_CFG.read_text(encoding="utf-8-sig")
    for tag, value in {
        "IP": "127.0.0.1",
        "ServerPort": SERVER_PORT,
        "SteamPort": SERVER_PORT + 1000,
        "ServerName": "Chat Test",
        "WorldName": WORLD_NAME,
        "PauseGameWhenEmpty": "false",
        "AutoRestartEnabled": "false",
        "IgnoreLastSession": "true",
        "RemoteApiEnabled": "false",
        "LoadWorld": WORLD,
        # !save answers twice, and only to an admin
        "Administrators": f"<unsignedLong>{CLIENT_ID}</unsignedLong>",
    }.items():
        text, count = re.subn(
            rf"<{tag}>.*?</{tag}>|<{tag} />",
            lambda _, tag=tag, value=value: f"<{tag}>{value}</{tag}>",
            text,
            flags=re.S,
        )
        assert count == 1, tag
    DS_DATA.mkdir(parents=True, exist_ok=True)
    (DS_DATA / "SpaceEngineers-Dedicated.cfg").write_text(text, encoding="utf-8")


def pid_alive(pid_file: Path, marker: str) -> int | None:
    try:
        pid = int(pid_file.read_text())
        if marker.encode() in Path(f"/proc/{pid}/cmdline").read_bytes():
            return pid
    except (OSError, ValueError):
        pass
    return None


def start_server(timeout: float = 300) -> None:
    log = DS / "server.log"
    process = subprocess.Popen(
        [
            str(MAGNETAR / "MagnetarInterim.bin"),
            "-multiInstance",
            "-stableLogs",
            "-noimplicitmod",
            "-consent",
            "deny",
            "-config",
            str(DS_CONFIG),
            "-ds64",
            str(DS64),
            "-path",
            str(DS_DATA),
        ],
        cwd=MAGNETAR,
        env={**os.environ, "SE_DIRECT_TRANSPORT": "1"},
        stdout=open(log, "w"),
        stderr=subprocess.STDOUT,
        stdin=subprocess.DEVNULL,
        start_new_session=True,
    )
    (DS / "server.pid").write_text(str(process.pid))
    deadline = time.monotonic() + timeout
    while "Game ready" not in log.read_text(errors="replace"):
        if process.poll() is not None or time.monotonic() > deadline:
            raise RuntimeError(f"The server did not get ready, see {log}")
        time.sleep(1)


def stop(pid_file: Path, marker: Path, timeout: float = 60) -> None:
    pid = pid_alive(pid_file, str(marker))
    if pid is None:
        return
    os.kill(pid, signal.SIGTERM)
    deadline = time.monotonic() + timeout
    while pid_alive(pid_file, str(marker)):
        if time.monotonic() > deadline:
            os.kill(pid, signal.SIGKILL)
            break
        time.sleep(1)


# --- client --------------------------------------------------------------------


def prepare_client(mode: str) -> None:
    if not LAUNCHER.exists():
        shutil.rmtree(PULSAR, ignore_errors=True)
        subprocess.run(
            [str(NEW_INSTANCE), str(PULSAR), str(PULSAR_TEMPLATE)],
            check=True,
            stdout=subprocess.DEVNULL,
        )
        shutil.copy2(PULSAR / "Interim.bin", LAUNCHER)
        # Current Pulsar instances already have their SE1 profile in Legacy.
        if not (PULSAR / "Legacy").exists():
            for name in ("config.xml", "Sources", "Profiles", "GitHub"):
                source = PULSAR_TEMPLATE / "Interim" / name
                if source.is_dir():
                    shutil.copytree(source, PULSAR / "Interim" / name)
                elif source.exists():
                    (PULSAR / "Interim").mkdir(exist_ok=True)
                    shutil.copy2(source, PULSAR / "Interim" / name)
            (PULSAR / "Legacy").symlink_to("Interim")
    data = PULSAR / "Legacy"
    sources = data / "Sources" / "sources.xml"
    # Fetch the hub again: an old snapshot pins a LinuxCompat for an older game
    sub(
        sources,
        r"<MaxSourceAge>\d+</MaxSourceAge>",
        "<MaxSourceAge>0</MaxSourceAge>",
        0,
    )
    register_source(sources, "remote", SRC / "remote", "Remote.xml")
    register_source(
        sources, "direct-transport", SRC / "dt", "DirectTransportClient.xml"
    )
    register_source(sources, "chat-probe", PROBE_SRC, "ChatProbe.xml")
    dev = ["remote", "direct-transport", PROBE_ID]
    if mode == "bt":
        register_source(sources, "better-terminal", BT, "BetterTerminal.xml")
        dev.append(
            re.search(r"<Id>(.*?)</Id>", (BT / "BetterTerminal.xml").read_text()).group(
                1
            )
        )
    (data / "Profiles" / "Current.xml").write_text(profile([], dev), encoding="utf-8")

    shutil.rmtree(APPDATA, ignore_errors=True)
    APPDATA.mkdir(parents=True)
    (APPDATA / "Remote.cfg").write_text(
        f"""<?xml version="1.0" encoding="utf-8"?>
<PluginConfig xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
  <Enabled>true</Enabled>
  <ListenIP>127.0.0.1</ListenIP>
  <ListenPort>{REMOTE_PORT}</ListenPort>
  <AdminPassword>SpaceEngineers</AdminPassword>
</PluginConfig>
""",
        encoding="utf-8",
    )
    shutil.copy(GAME_CFG, APPDATA / "SpaceEngineers.cfg")
    set_client_cfg(APPDATA / "SpaceEngineers.cfg")
    shutil.rmtree(PROBE, ignore_errors=True)
    PROBE.mkdir(parents=True)


# Skips the screens of a game's first run (MySandboxGame.ShowIntroMessages), which a host where
# nobody started the game by hand shows over the respawn screen. As se1/cluster's clients.py.
CLIENT_CFG = {
    "FirstTimeRun": "False",
    "WelcomeScreenCurrentStatus": "1",
    "GDPRConsent": "False",
    "GDPRConsentSentUpdated": "True",
    "GoodBotHints": "False",
}


def set_client_cfg(cfg: Path) -> None:
    text = cfg.read_text(encoding="utf-8-sig")
    for key, value in CLIENT_CFG.items():
        pattern = rf"(<Key>{key}</Key>\s*<Value>\s*<Value[^>]*>)[^<]*(</Value>)"
        if re.search(pattern, text):
            text = re.sub(pattern, lambda m: m.group(1) + value + m.group(2), text)
        else:
            item = f'<item><Key>{key}</Key><Value><Value xsi:type="xsd:string">{value}</Value></Value></item>\n'
            text = text.replace("</dictionary>", item + "</dictionary>", 1)
    cfg.write_text(text, encoding="utf-8")


def start_client() -> RemoteAPI:
    log = open(APPDATA / "launch.log", "w")
    process = subprocess.Popen(
        [
            str(LAUNCHER),
            "-multiInstance",
            "-lazySteam",
            "--no-steam",
            "-noprompt",
            "-noupdate",
            "-nosplash",
            "-stablelogs",
            "-sources",
            "-appdata",
            str(APPDATA),
            "-bin64",
            str(BIN64),
            "--headless",
            "--no-audio",
            "--quality",
            "minimal",
            "--resolution",
            os.environ.get("RIG_RESOLUTION", "1280x720"),
            "--connect",
            f"127.0.0.1:{SERVER_PORT}",
            "--client-id",
            str(CLIENT_ID),
            "--client-name",
            CLIENT_NAME,
        ],
        cwd=PULSAR,
        env={**os.environ, "CHATPROBE_DIR": str(PROBE)},
        stdout=log,
        stderr=subprocess.STDOUT,
        stdin=subprocess.DEVNULL,
        start_new_session=True,
    )
    (APPDATA / "game.pid").write_text(str(process.pid))
    api = RemoteAPI(
        f"http://127.0.0.1:{REMOTE_PORT}", username="admin", password="SpaceEngineers"
    )
    api.wait_for_api(max_wait=300)
    deadline = time.monotonic() + 420
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise RuntimeError("The client exited, see c0-data/launch.log")
        try:
            respawn(api)
        except Exception:  # noqa: BLE001 -- not in the world yet
            pass
        try:
            # Answers 503 while there is no character
            if api.get_state().get("ready") and api.get_character().get(
                "state"
            ) not in (None, "dead"):
                return api
        except Exception:  # noqa: BLE001
            pass
        time.sleep(2)
    raise TimeoutError("The client has no character in the world")


def respawn(api: RemoteAPI) -> None:
    """The joining client gets the respawn screen, not the save's character. Click
    Respawn once the screen has a selected row, as se1/cluster's bench.py does."""
    medicals = [s for s in api.list_screens() if s.get("type") == "MyGuiScreenMedicals"]
    if not medicals:
        return
    state = api.get_respawn_state()
    if (
        state.get("identityPresent")
        and state.get("haveSelection")
        and state.get("respawnButtonEnabled")
    ):
        api.control_click(text="Respawn", screen=medicals[0]["index"])


# --- the test ------------------------------------------------------------------


def probe(command: str, timeout: float = 20) -> str:
    out = PROBE / "out"
    seen = out.read_text() if out.exists() else ""
    # Renamed into place, so the probe never reads a file without its text
    (PROBE / "cmd.new").write_text(command)
    (PROBE / "cmd.new").rename(PROBE / "cmd")
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        text = out.read_text() if out.exists() else ""
        if len(text) > len(seen):
            line = text[len(seen) :].strip()
            return line.split(" ", 1)[1] if " " in line else ""
        time.sleep(0.2)
    return "(no answer)"


def wait_probe(command: str, accept, timeout: float = 15) -> str:
    deadline = time.monotonic() + timeout
    value = probe(command)
    while not accept(value) and time.monotonic() < deadline:
        time.sleep(0.3)
        value = probe(command)
    return value


class Chat:
    def __init__(self, api: RemoteAPI, mode: str, evidence: Path | None):
        self.api = api
        self.bt = mode == "bt"
        self.evidence = evidence

    def shot(self, name: str) -> None:
        if self.evidence:
            self.evidence.mkdir(parents=True, exist_ok=True)
            (self.evidence / f"{name}.png").write_bytes(self.api.screenshot_bytes())

    def open(self) -> bool:
        if probe("screen") != "MyGuiScreenGamePlay":
            return True  # Side Chat stays open after a send
        self.api.key("Enter")
        screen = wait_probe("screen", lambda s: s != "MyGuiScreenGamePlay", timeout=5)
        return screen in ("Better Side Chat", "MyGuiScreenChat")

    def close(self) -> None:
        self.api.key("Escape")
        wait_probe("screen", lambda s: s == "MyGuiScreenGamePlay", timeout=5)

    def leave(self) -> None:
        """Enter on the empty input."""
        self.api.key("Enter")
        wait_probe("screen", lambda s: s == "MyGuiScreenGamePlay", timeout=5)

    def send(self, text: str) -> str:
        """Sends the text and returns the screen open after the send."""
        self.api.type_text(text)
        wait_probe("draft", lambda d: d == text, timeout=5)
        self.api.key("Enter")
        if self.bt:
            # Side Chat stays open and clears the draft.
            wait_probe("draft", lambda d: d == "", timeout=5)
            time.sleep(0.5)
            return probe("screen")
        return wait_probe("screen", lambda s: s == "MyGuiScreenGamePlay", timeout=5)

    def tab(self, step: int) -> None:
        self.api.key("PageDown" if step > 0 else "PageUp", ["LeftControl"])
        time.sleep(0.5)

    def rows(self) -> list[str]:
        return probe("transcript").split(" ¦ ")


def answer(chat: Chat, command: str, last: str) -> list[str]:
    """Sends a command and returns its row and the rows below it once LAST shows."""
    chat.send(command)
    deadline = time.monotonic() + 20
    rows = chat.rows()
    while last not in rows and time.monotonic() < deadline:
        time.sleep(1)
        rows = chat.rows()
    start = len(rows) - 1 - rows[::-1].index(command) if command in rows else len(rows)
    return rows[start:]


def command_checks(chat: Chat) -> None:
    """Server and mod commands answer in the tab they were sent from."""
    chat.tab(1)
    chat.tab(1)  # Nearby, from Global
    rows = answer(chat, "!save", "World saved.")
    check(
        "server command answers in Nearby",
        rows[:3] == ["!save", "Saving world…", "World saved."],
        str(rows[:4]),
    )
    rows = answer(chat, "!probe", "probe answer")
    check(
        "mod command answers in Nearby",
        rows[:2] == ["!probe", "probe answer"],
        str(rows),
    )
    probe("direct 1234567|Ghost")
    time.sleep(0.5)
    rows = answer(chat, "!probe", "probe answer")
    check(
        "mod command answers in a whisper",
        rows == ["!probe", "probe answer"],
        str(rows),
    )
    rows = chat.rows()
    check(
        "unrelated system messages stay out of a whisper",
        HUD_MESSAGE not in rows,
        f"last: {rows[-3:]}",
    )
    rows = answer(chat, "!save", "World saved.")
    check(
        "server command answers in a whisper",
        rows[:3] == ["!save", "Saving world…", "World saved."],
        str(rows[:4]),
    )
    chat.shot("6-whisper-commands")
    probe("global")
    time.sleep(0.5)
    rows = chat.rows()
    check(
        "the answers are not in Global",
        "probe answer" not in rows and rows.count("World saved.") == 0,
        f"last: {rows[-3:]}",
    )


def channel_command_checks(chat: Chat) -> None:
    """/f, /g and /w switch the tab, and their message goes to that channel only."""
    probe("global")
    time.sleep(0.5)
    chat.send("/f rig secret")
    rows = chat.rows()
    chat.shot("9-channel-command")
    check(
        "/f from Global sends to Faction and opens its tab",
        FACTION_MESSAGE in rows and rows[-1] == "rig secret",
        f"last: {rows[-3:]}",
    )
    chat.send("/g")
    rows = chat.rows()
    check(
        "/g alone opens Global, which never got the message",
        "hello two" in rows and not any("rig secret" in row for row in rows),
        f"last: {rows[-3:]}",
    )
    text = "/w Nobody rig whisper"
    chat.api.type_text(text)
    wait_probe("draft", lambda d: d == text, timeout=5)
    chat.api.key("Enter")
    time.sleep(1)
    draft, rows = probe("draft"), chat.rows()
    check(
        "/w to an unknown player keeps the draft and sends nothing",
        draft == text and text not in rows,
        f"draft {draft!r}, last: {rows[-3:]}",
    )
    chat.api.key("A", ["LeftControl"])
    chat.api.key("Delete")
    wait_probe("draft", lambda d: d == "", timeout=5)


def row_fit_check(chat: Chat) -> None:
    """DIS-0145: a player's name starts with the platform icon, which is taller
    than a line of text. A wrapped message under such a name lost the bottom of
    its last line."""
    probe(f"show [\ue030{CLIENT_NAME}] LRB-CCP|{BROADCAST_MESSAGE}")
    time.sleep(1)
    chat.open()
    time.sleep(0.5)
    chat.shot("0-platform-icon-author")
    value = probe("rowfit")
    match = re.search(r"worst (-?[\d.]+) px", value)
    check(
        "a wrapped message under a platform icon name is as tall as its row",
        match is not None and abs(float(match.group(1))) <= 0.5,
        value,
    )
    chat.close()


def run_checks(chat: Chat) -> None:
    setup = probe("setup", timeout=30)
    check("setup", setup.startswith("faction"), setup)
    if chat.bt:
        row_fit_check(chat)

    # DIS-0129, SE-2550
    probe(f"show GV Sorter|{HUD_MESSAGE}")
    probe(f"scripted [D] Relay|{RELAYED_MESSAGE}")
    time.sleep(1)
    chat.shot("1-hud-message")
    check("chat input opens", chat.open(), probe("screen"))
    tabs = ["Global", "Faction", "Nearby"] if chat.bt else ["HUD"]
    for index, tab in enumerate(tabs):
        if index:
            chat.tab(1)
        rows = chat.rows()
        check(
            f"HUD-only mod message in {tab}",
            HUD_MESSAGE in rows,
            f"{len(rows)} rows, last: {rows[-3:]}",
        )
        relayed = tab in ("Global", "HUD")
        check(
            f"relayed server message {'in' if relayed else 'not in'} {tab}",
            (RELAYED_MESSAGE in rows) == relayed,
            f"{len(rows)} rows, last: {rows[-3:]}",
        )
        if tab == "Faction":
            chat.shot("1-faction-tab")
    if chat.bt:
        chat.tab(1)  # back to Global
        value = probe("option ServerMessagesInEveryTab=true")
        for tab in tabs[1:]:
            chat.tab(1)
            rows = chat.rows()
            check(
                f"relayed server message in {tab} with the option on",
                RELAYED_MESSAGE in rows,
                f"option {value}, last: {rows[-3:]}",
            )
            if tab == "Faction":
                chat.shot("1-faction-tab-option-on")
        probe("option ServerMessagesInEveryTab=false")
        chat.tab(1)  # back to Global

    # DIS-0135
    value = probe("chatentry")
    check("mods see the chat input open", value == "True", f"ChatEntryVisible={value}")
    chat.close()
    value = probe("chatentry")
    check(
        "mods see the chat input closed", value == "False", f"ChatEntryVisible={value}"
    )

    # DIS-0131
    chat.open()
    after_send = chat.send("hello one")
    if chat.bt:
        check(
            "Side Chat stays open after a Global send",
            after_send == "Better Side Chat",
            after_send,
        )
    chat.open()
    chat.send("hello two")
    chat.open()
    recalled = []
    # The stock chat walks into empty history slots past the oldest, so stay above it
    for key in ("Up", "Up", "Down", "Down"):
        chat.api.key(key)
        time.sleep(0.4)
        recalled.append(probe("draft"))
    check(
        "Up and Down recall sent messages",
        recalled == ["hello two", "hello one", "hello two", ""],
        str(recalled),
    )
    chat.close()

    # DIS-0136
    chat.open()
    if chat.bt:
        chat.tab(1)  # Faction
        rows = chat.rows()
        check(
            "Global chat not in Faction",
            "hello one" not in rows and "hello two" not in rows,
            f"last: {rows[-3:]}",
        )
        chat.send(FACTION_MESSAGE)
    after_send = chat.send("!save")
    if chat.bt:
        check(
            "Side Chat stays open after a Faction send",
            after_send == "Better Side Chat",
            after_send,
        )
    time.sleep(1)
    deadline = time.monotonic() + 20
    chat.open()
    rows = chat.rows()
    while "World saved." not in rows and time.monotonic() < deadline:
        time.sleep(1)
        rows = chat.rows()
    chat.shot("2-command-replies")
    tail = rows[rows.index("!save") :] if "!save" in rows else rows[-4:]
    check(
        "command replies right below the command",
        (
            tail[:3] == ["!save", "Saving world…", "World saved."]
            if chat.bt
            else "World saved." in rows
        ),
        str(tail[:4]),
    )
    if chat.bt:
        chat.tab(-1)  # Global
        rows = chat.rows()
        check(
            "the replies are not in Global",
            "World saved." not in rows,
            f"last: {rows[-3:]}",
        )
        check(
            "Faction chat not in Global, Global chat still there",
            FACTION_MESSAGE not in rows and "hello two" in rows,
            f"last: {rows[-4:]}",
        )
    if chat.bt:
        command_checks(chat)
        channel_command_checks(chat)

    # DIS-0130
    chat.leave()
    started = time.monotonic()
    value = probe("fade")
    check(
        "Enter on an empty input leaves the transcript up",
        value in ("1", "1.0"),
        f"alpha {value}",
    )
    chat.shot("3-closed")
    value = wait_probe("fade", lambda v: v in ("0", "0.0"), timeout=15)
    elapsed = time.monotonic() - started
    check(
        "the HUD transcript fades out",
        value in ("0", "0.0") and elapsed > 2,
        f"alpha {value} after {elapsed:.1f} s",
    )
    chat.shot("4-faded")
    probe(f"show GV Sorter|{HUD_MESSAGE} again")
    value = wait_probe("fade", lambda v: v in ("1", "1.0"), timeout=5)
    check(
        "a new message shows the transcript again",
        value in ("1", "1.0"),
        f"alpha {value}",
    )
    chat.shot("5-new-message")
    if chat.bt:
        chat.open()
        chat.close()
        value = wait_probe("fade", lambda v: v in ("0", "0.0"), timeout=1)
        check(
            "Escape hides the transcript at once",
            value in ("0", "0.0"),
            f"alpha {value}",
        )
        # SE-2550: the "Server messages in every tab" option, for the PR
        value = probe("settings", timeout=30)
        time.sleep(1)
        chat.shot("7-comms-settings")
        check("Comms settings open", value == "done", value)
        chat.api.key("Escape")


def intercepted_draft(client: Client, channel: str, chat: Chat) -> None:
    message = ".help" if channel == "Faction" else "Are you open?"
    before = int(probe("handled"))
    client.type_draft(message)
    client.press("Enter")
    feedback = client.control("BetterChatDraftFeedback")
    notice = feedback and feedback["properties"].get("text")
    cleared = client.draft() == ""
    if channel == "Private":
        chat.shot("8-intercepted-whisper")
    client.press("Enter")
    calls = int(probe("handled")) - before
    client.press("Up")
    check(
        f"{channel} clears handled text, shows the notice and recalls it on Up",
        cleared
        and notice == "A mod handled this text. Press Up to recall it."
        and calls == 1
        and client.draft() == message
        and not client.control("BetterChatDraftFeedback")
        and not client.observe(message),
        f"{cleared=}, {notice=}, {calls=}, recalled={client.draft()!r}",
    )


def comms_checks(chat: Chat) -> None:
    with Client(chat.api.base_url) as client:
        client.gameplay()
        chat.open()
        chat.send(".help")
        cleared = probe("draft") == ""
        client.press("Up")
        check(
            "Side Chat still clears and recalls mod input",
            cleared and probe("draft") == ".help",
            f"{cleared=}, recalled={probe('draft')!r}",
        )
        client.press("Down")
        chat.close()
        client.press("Enter", "LeftControl")
        wait(
            lambda: client.control("BetterChatPlayers"), "Ctrl+Enter did not open Comms"
        )
        for channel in ("Global", "Faction"):
            pick(client, channel)
            intercepted_draft(client, channel, chat)

        sebot = os.environ.get("RIG_SEBOT")
        if sebot:
            whisper_check(client, chat, sebot)
        else:
            print(
                "CHECK SKIP NPC whisper: set RIG_SEBOT to the sebot executable",
                flush=True,
            )


def whisper_check(client: Client, chat: Chat, sebot: str) -> None:
    name = "Trader Mary"
    message = "Hello Mary"
    port = REMOTE_PORT + 1
    with (ROOT / "sebot.log").open("w") as log:
        bot = subprocess.Popen(
            [
                sebot,
                "pilot",
                "--connect",
                f"127.0.0.1:{SERVER_PORT}",
                "--client-id",
                str(CLIENT_ID + 1),
                "--client-name",
                name,
                "--port",
                str(port),
            ],
            stdout=log,
            stderr=subprocess.STDOUT,
        )
    try:
        wait(
            lambda: any(
                row["cells"][0] == name and row["cells"][-1] != "Offline"
                for row in client.control("BetterChatPlayers")["properties"]["rows"]
            ),
            "NPC missing from Comms",
            timeout=30,
        )
        private(client, name)
        intercepted_draft(client, "Private", chat)
        client.press("A", "LeftControl")
        client.type_draft(message)
        client.press("Enter")
        wait(
            lambda: client.draft() == "" and client.label(message),
            "Whisper missing from Comms history",
        )
        client.type_draft("!probe")
        client.press("Enter")
        wait(lambda: client.label("probe answer"), "Mod command lost in Comms")
        client.type_draft("!unclaimedprobe")
        client.press("Enter")
        wait(
            lambda: client.label("!unclaimedprobe") and client.draft() == "",
            "Unclaimed command missing",
        )

        with Client(f"http://127.0.0.1:{port}") as npc:

            def received():
                return [
                    (row["text"], row["channel"])
                    for row in npc.read("bot/chat")["lines"]
                    if row["authorId"] == CLIENT_ID
                ]

            wait(received, "NPC did not receive the whisper")
            time.sleep(1)  # Allow a later command or duplicate to reach the NPC.
            lines = received()
            check(
                "NPC gets the edited whisper once and neither command",
                lines == [(message, "Private")],
                str(lines),
            )

            # Quick Chat whispers reach 200 m or as far as the radio does
            client.gameplay()
            where = npc.read("character")["position"]
            chat.api.character_teleport(where[0] + 60, where[1], where[2])
            time.sleep(5)
            chat.open()
            probe("global")
            time.sleep(0.5)
            text = f"/w {name} from Quick Chat"
            chat.api.type_text(text)
            wait_probe("draft", lambda d: d == text, timeout=5)
            chat.api.key("Enter")
            time.sleep(2)
            lines, rows = received()[1:], chat.rows()
            chat.shot("10-whisper-command")
            check(
                "/w with a name of two words whispers the message to that player",
                lines == [("from Quick Chat", "Private")]
                and rows[-1] == "from Quick Chat",
                f"NPC got {lines}, draft {probe('draft')!r}, last: {rows[-3:]}",
            )
    finally:
        bot.terminate()
        try:
            bot.wait(timeout=10)
        except subprocess.TimeoutExpired:
            bot.kill()
            bot.wait()


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=["bt", "vanilla"])
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()

    stop(APPDATA / "game.pid", APPDATA)
    stop(DS / "server.pid", DS_CONFIG)
    prepare_server()
    prepare_client(args.mode)
    started = time.monotonic()
    try:
        start_server()
        print(f"server ready after {time.monotonic() - started:.0f} s", flush=True)
        api = start_client()
        print(
            f"client in the world after {time.monotonic() - started:.0f} s", flush=True
        )
        chat = Chat(api, args.mode, args.evidence)
        run_checks(chat)
        if chat.bt:
            comms_checks(chat)
    except Exception as error:  # noqa: BLE001
        check("rig", False, f"{type(error).__name__}: {error}")
    finally:
        stop(APPDATA / "game.pid", APPDATA, timeout=30)
        stop(DS / "server.pid", DS_CONFIG)
    passed = sum(ok for _, ok, _ in results)
    skipped = args.mode == "bt" and not os.environ.get("RIG_SEBOT")
    print(
        f"RESULT {'PASS' if passed == len(results) else 'FAIL'} {passed}/{len(results)} checks"
        + (", NPC whisper skipped" if skipped else ""),
        flush=True,
    )
    return 0 if passed == len(results) else 1


if __name__ == "__main__":
    sys.exit(main())

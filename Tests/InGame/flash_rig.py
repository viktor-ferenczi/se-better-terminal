"""Count Control Panel rebuilds while a projection gets welded (SE-2467).

With the Terminal open on a block, every terminal block built on the same grid
must leave the selected block's properties panel and the block list alone.

Drive one client with a survival world open, the FlashProbe folder loaded as a
dev folder plugin and the game started with FLASHPROBE_DIR set to an empty
folder; pass the same folder here. Load Better Terminal next to it to test the
plugin, leave it out to see what the game does on its own. The world needs room
in the character's inventory for the components of the welded blocks (an
inventory size multiplier of 20 is enough for 12). Put se_remote.py from
Remote's se-remote skill on PYTHONPATH and SE_REMOTE_URL to the client's Remote
API.

    python3 Tests/InGame/flash_rig.py --probe-dir FOLDER

It pastes a small station (projector, battery, armor block), opens the Control
Panel on the battery and projects the station with a row of cargo containers.
"instant" welds the row with creative tools, a whole block at a time. "weld"
starts each block at construction stage, then welds them all to full in small
steps, the way a hand welder does. ":projector" selects the projector instead.
Each prints the number of rebuilds of the properties panel, of its controls and
of the block list, and PASS when there were none and the selection stayed put.
With the battery selected it then shows and hides a probe control on batteries,
which must still rebuild the controls.

The flicker of SE-2467 needs Multigrid Projector loaded too: it raises
PropertiesChanged on the projector after every projection update, and the game
rebuilt the controls of the selected projector each time.
"""

import argparse
import sys
import time
from pathlib import Path

from se_remote import RemoteAPI

PROJECTOR = (0, 0, 0)
BATTERY = (1, 0, 0)
STATION = [
    ("Projector", "LargeProjector", PROJECTOR, ""),
    (
        "BatteryBlock",
        "LargeBlockBatteryBlock",
        BATTERY,
        "<CurrentStoredPower>3</CurrentStoredPower>",
    ),
    ("CubeBlock", "LargeBlockArmorBlock", (-1, 0, 0), ""),
]
# What the projected row is made of: cargo containers draw no power, gyroscopes do
ROWS = {
    "cargo": ("CargoContainer", "LargeBlockSmallContainer"),
    "gyro": ("Gyro", "LargeBlockGyro"),
    "sorter": ("ConveyorSorter", "LargeBlockConveyorSorter"),
    "timer": ("TimerBlock", "TimerBlockLarge"),
}


def blueprint(name: str, blocks) -> str:
    """A bp.sbc document of one static large grid"""
    cubes = "".join(
        f'<MyObjectBuilder_CubeBlock xsi:type="MyObjectBuilder_{kind}">'
        f'<SubtypeName>{subtype}</SubtypeName><Min x="{x}" y="{y}" z="{z}" />{extra}'
        "</MyObjectBuilder_CubeBlock>"
        for kind, subtype, (x, y, z), extra in blocks
    )
    return (
        '<?xml version="1.0"?>'
        '<Definitions xmlns:xsd="http://www.w3.org/2001/XMLSchema" '
        'xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><ShipBlueprints>'
        '<ShipBlueprint xsi:type="MyObjectBuilder_ShipBlueprintDefinition">'
        f'<Id Type="MyObjectBuilder_ShipBlueprintDefinition" Subtype="{name}" />'
        "<CubeGrids><CubeGrid><SubtypeName /><EntityId>0</EntityId>"
        "<PersistentFlags>CastShadows InScene</PersistentFlags>"
        '<PositionAndOrientation><Position x="0" y="0" z="0" />'
        '<Forward x="0" y="0" z="-1" /><Up x="0" y="1" z="0" /></PositionAndOrientation>'
        f"<GridSizeEnum>Large</GridSizeEnum><CubeBlocks>{cubes}</CubeBlocks>"
        "<IsStatic>true</IsStatic><IsUnsupportedStation>true</IsUnsupportedStation>"
        f"<DisplayName>{name}</DisplayName></CubeGrid></CubeGrids>"
        "</ShipBlueprint></ShipBlueprints></Definitions>"
    )


def probe(api, folder: Path, command: str, timeout: float = 30) -> str:
    out = folder / "out"
    seen = out.read_text() if out.exists() else ""
    (folder / "cmd").write_text(command)
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        text = out.read_text() if out.exists() else ""
        if len(text) > len(seen):
            return text[len(seen) :].strip()
        try:
            api.ping()
        except Exception:
            return f"{command} FAIL the game crashed"
        time.sleep(0.25)
    return f"{command} FAIL no answer in {timeout:.0f} s"


def wait_for(read, until, timeout: float = 30.0):
    deadline = time.monotonic() + timeout
    value = read()
    while not until(value) and time.monotonic() < deadline:
        time.sleep(0.25)
        value = read()
    return value


def counters(line: str) -> dict:
    """'count panel 0 controls 1 ... order 1,2,3' -> {'panel': '0', ...}"""
    words = line.split()[1:]
    return dict(zip(words[::2], words[1::2]))


def run(api, folder: Path, mode: str, blocks: int, steps: int) -> str:
    """mode: instant, weld or place (the cube builder instead of a projection), then optionally :projector to open the Control Panel on
    the projector instead of the battery, :gyro to project gyroscopes and :hidden
    to hide the new blocks from the terminal, as the Ship Organizer does"""
    words = mode.split(":")
    place = words[0] == "place"
    instant = words[0] in ("instant", "place")
    kind, subtype = ROWS[next((w for w in words if w in ROWS), "cargo")]
    api.set_admin_flag("creativeTools", instant)
    character = api.get_character()
    position = tuple(
        p + 40.0 * u for p, u in zip(character["position"], character["up"])
    )
    grid = api.paste_blueprint(
        xml=blueprint("Flash station", STATION), position=position
    )[0]["entityId"]
    try:
        projector = api.get_block(grid, PROJECTOR)["entityId"]
        battery = api.get_block(grid, BATTERY)["entityId"]
        selected = projector if "projector" in words else battery
        # Blueprints made by the Ship Organizer hide blocks from the terminal
        extra = "<ShowInTerminal>false</ShowInTerminal>" if "hidden" in words else ""
        row = [(kind, subtype, (-2 - i, 0, 0), extra) for i in range(blocks)]

        opened = probe(api, folder, f"open {selected}")
        if " READY " not in f" {opened} ":
            return f"{mode} FAIL {opened}"
        if not instant:
            stocked = probe(
                api, folder, f"stock MyObjectBuilder_{kind}/{subtype} {blocks}"
            )
            if "PASS" not in stocked:
                return f"{mode} FAIL {stocked}"

        def built():
            return len(api.list_cubes(grid)["cubes"]) - len(STATION)

        if place:
            # The cube builder's request, one block at a time
            for _, sub, cell, _ in row:
                api.character_build_block(grid, cell, sub)
                time.sleep(0.3)
            wait_for(built, lambda n: n >= blocks)
            if built() < blocks:
                return f"{mode} FAIL placed {built()}/{blocks} blocks"
        else:
            api.load_projection(projector, xml=blueprint("Flash row", STATION + row))
            stats = wait_for(
                lambda: api.get_block(grid, PROJECTOR)["projector"],
                lambda s: s["isProjecting"] and s["remainingBlocks"] == blocks,
            )
            if stats["remainingBlocks"] != blocks:
                return f"{mode} FAIL projection {stats}"

            # One pass requests what touches the built grid, so a row takes several
            deadline = time.monotonic() + 60
            welded = None
            while built() < blocks and time.monotonic() < deadline:
                welded = api.weld_projection(projector, instant=instant)
                time.sleep(0.3)
            if built() < blocks:
                return (
                    f"{mode} FAIL built {built()}/{blocks} blocks, last pass {welded}"
                )
        if not instant:
            welded = probe(api, folder, f"weld {grid} {steps}")
            if "PASS" not in welded:
                return f"{mode} FAIL {welded}"
        # Changes that the game delays to a later frame
        time.sleep(1)

        c = counters(probe(api, folder, "count"))
        if "panel" not in c:
            return f"{mode} FAIL count {c}"
        listed = int(c["listed"])
        ok = (
            c["panel"] == c["reload"] == c["init"] == "0"
            # Building blocks never changes the selected block's control set
            and c["controls"] == "0"
            and c["same_panel"] == "1"
            and c["selected"] == str(selected)
            and listed == len(STATION) - 1 + blocks
            and (c["shown"] == str(len(STATION) - 1) if "hidden" in words else True)
        )
        # A real change of the control set must still rebuild the panel
        toggles = ""
        if "projector" not in words:
            toggles = [probe(api, folder, "toggle") for _ in range(2)]
            followed = all(" PASS " in r for r in toggles)
            ok = ok and followed
            toggles = f", control set changes {'followed' if followed else toggles}"
        how = (
            "placed one by one"
            if place
            else "built at once" if instant else f"welded in {steps} steps each"
        )
        return (
            f"{mode} {'PASS' if ok else 'FAIL'} {blocks} blocks {how}:"
            f" panel rebuilds {c['panel']}, panel control rebuilds {c['controls']},"
            f" properties changed {c.get('props', '?')},"
            f" list reloads {c['reload']}, panel reinits {c['init']},"
            f" same panel {'yes' if c['same_panel'] == '1' else 'no'},"
            f" selection {'kept' if c['selected'] == str(selected) else 'lost (' + c['selected'] + ')'},"
            f" listed {listed} blocks{toggles}"
        )
    finally:
        probe(api, folder, "close")
        api.close_grid(grid)
        api.set_admin_flag("creativeTools", False)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--probe-dir", type=Path, required=True)
    parser.add_argument("--blocks", type=int, default=12)
    parser.add_argument("--steps", type=int, default=10)
    parser.add_argument("modes", nargs="*", default=["instant", "weld"])
    args = parser.parse_args()
    api = RemoteAPI()
    if not api.get_state().get("ready"):
        sys.exit("FAIL no world is loaded")
    lines = []
    for mode in args.modes:
        lines.append(run(api, args.probe_dir, mode, args.blocks, args.steps))
        print(lines[-1], flush=True)
    failed = [line for line in lines if " PASS " not in line]
    print(
        "FAIL" if failed else "PASS", f"{len(lines) - len(failed)}/{len(lines)} modes"
    )
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

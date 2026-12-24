# Better Terminal in-game checks

Use the workspace's isolated client and dedicated-server procedures. Give
each client a separate Remote port. Put the Better Terminal client and one
stock chat client in the same faction. Keep a second stock chat client
outside that faction. Start the Better Terminal client in a fresh session
without any existing private messages from the stock peer on the current
date. Include Remote's `se_remote.py` on `PYTHONPATH`.

Run the Comms regression against those three clients.

```sh
python3 Tests/InGame/comms_rig.py \
  --plugin-port 25210 --peer-port 25211 --outsider-port 25212 \
  --own-name Engineer --peer-name Nera --size 1360x900 --evidence evidence
```

Use the actual ports, display names, and resolution of your isolated clients.
The runner uses native inputs and real sends. It verifies Global, Faction
and private delivery, both unread dividers, local-author searches, stock
mode, and the existing Control Panel. When enhanced Contracts is present
in the checkout, it checks that the Comms setting does not change it.

To cover startup with the feature disabled, uncheck **Enhanced Comms** in
Better Terminal settings, close the dialog and restart the plugin client.
Run the same command with `--disabled-start`. It verifies both stock routes
and re-enables enhanced Comms at the end.

The avatar tier, Steamworks binding, rounded-mask and saved-preference
checks run outside the game with the compiled plugin and installed game
assemblies.

```sh
dotnet build ClientPlugin/ClientPlugin.csproj -c Release -p:Bin64="$SE_BIN64" -p:RunPostBuildEvent=Never
dotnet run --project Tests/CommsTests/CommsTests.csproj -c Release -- \
  "$SE_BIN64" ClientPlugin/bin/Release/net10.0/BetterTerminal.dll
```

The binding checks do not require a Steam login. Use a real online Steam
contact to check avatar retrieval in an authenticated client.

When Steam has no picture for a sender, it returns its gray "?". NPC bots
with made-up Steam IDs and players without an avatar get that picture, and
Comms shows their initials tile instead. CommsTests checks this against the
blank avatars of the local Steam client (`graphics/avatar_*blank.png`).
To see it in the game without Steam, load the `AvatarProbe` folder as a dev
folder plugin next to Better Terminal in one isolated client. The probe
answers Steamworks' avatar calls with Steam's blank picture, read as raw
RGBA files (`avatar_32blank.rgba`, `avatar_64blank.rgba` and
`avatar_184blank.rgba`) from the folder in `AVATARPROBE_BLANKS`. It also adds a
Global message from "Taxi1" once a world is loaded. With the world open:

```sh
SE_REMOTE_URL=http://127.0.0.1:PORT python3 Tests/InGame/avatar_rig.py comms.png
```

It saves a screenshot of Comms and passes when Taxi1 got the initials tile.

The GPS sharing rules (Allow, Deny and Confirm for Global and Faction chat)
have their own check, which needs only one Better Terminal client with a world
open. It sets each rule in Comms settings, sends messages with GPS coordinates
and answers the confirmation dialog. Add `--faction` if the character is in a
faction.

```sh
SE_REMOTE_URL=http://127.0.0.1:PORT python3 Tests/InGame/gps_rig.py --evidence evidence
```

The crash replays of SE-2176 need one Better Terminal client with an offline
world open that has a cargo container, and Enhanced Comms on. Load the
`CrashProbe` folder as a dev folder plugin next to Better Terminal and start
the game with `CRASHPROBE_DIR` set to an empty folder. The probe replays a
click below the last row of the Comms roster, Open Inventory from the block
context menu while the inventory controller's type buttons are not all there,
and a block search on a Control Panel that has already closed, the call
`/bt organize` set off after a block had left the grid. The last one crashes
a client without the fix, so it runs last. It also checks that the block
search of an open Control Panel still filters the list.

```sh
SE_REMOTE_URL=http://127.0.0.1:PORT python3 Tests/InGame/crash_rig.py --probe-dir "$CRASHPROBE_DIR"
```

The Side Chat checks of SE-2259 start their own Magnetar server and one
headless Pulsar client, so they need no open world. `chat_rig.py bt` loads
Better Terminal from `RIG_BT`, and `chat_rig.py vanilla` runs the same steps
on the stock chat. The `ChatProbe` test plugin shows a HUD-only message the
way mods do, reads the transcript, and shortens the fade-out time to 3 s.
The rig covers a wrapped message under a player name with the platform
icon, which must show its last line whole, HUD-only mod messages in every
tab, a chat line the server relays in Global only unless **Server messages
in every tab** is on (SE-2550), the chat input mods see as open (Text HUD API's F2), Up and Down
history, `!save` replies right below the command in the Faction tab, the
channel commands `/f`, `/g` and `/w`, and the fade-out. The environment variables
are listed at the top of the script. Linux only.

```sh
uv run --with httpx python Tests/InGame/chat_rig.py bt --evidence evidence
```

In `bt` mode, ChatProbe handles “Are you open?” and `.help` in the game's
`MessageEntered` event. The rig checks that Side Chat clears the input and
Up recalls it. In Ctrl+Enter Comms it checks Global and Faction for the
exact notice, an empty input, one call to the mod after two presses of
Enter, and the original text on Up.

Set `RIG_SEBOT` to the path of a `sebot` executable to repeat that check in
a private conversation. The NPC uses the second client ID and Remote port
in the same slot. The rig edits the recalled text, checks the transcript and verifies
that the NPC receives one private message. It also checks that the mod answers
`!probe` and that neither `!probe` nor the unhandled `!unclaimedprobe` reaches
the NPC. Without `RIG_SEBOT`, the summary marks the NPC check as skipped.

Some mods take every chat line while their HUD menu is open. Build Vision
does it from the moment Ctrl opens its peek on a nearby block. Ctrl+Enter
then opens Comms over the peek, and Build Vision stops reading input, so
the menu stays open and the whisper never goes out (SE-2884).
`hud_guard_rig.py` uses `chat_rig.py`'s server and client and a sebot NPC
from `RIG_SEBOT`. It whispers a GPS to the NPC from Comms twice, first
while ChatProbe's guard takes every line, then over a stuck Build Vision
menu, opened by holding Ctrl on the respawn pod after leaving it. Build
Vision and Rich HUD Master load as client mods from the workshop folder
next to the game. Their ids are in `RIG_MODS`. Set it empty to skip the
Build Vision step.

```sh
uv run --with httpx python Tests/InGame/hud_guard_rig.py --evidence evidence
```

# Comms

Better Terminal enhances the native **Comms** tab with a searchable player
directory, private conversations, transcript search and copy, and optional
local history for each server and account. It uses the game's Global, Faction,
and private chat delivery.

![Enhanced Comms](Comms.png "Enhanced Comms")

Open **Terminal → Comms** for the full view. With **Open direct messages with
Interact** enabled, a reachable player gets the game's yellow interaction
outline. Press the game's Interact binding to open their private conversation.
Comms settings choose the full view's opening conversation, transcript layout,
GPS sharing, local history and the send shortcut. Enter is the send default for
fresh settings. If you used standalone Better Chat, disable that plugin and keep
your existing chat settings and history.

## Side Chat

Side Chat stays on the gameplay HUD and shows the most recently selected public
channel. The transcript uses a mostly transparent tint and the Enhanced Comms
message colors. Use the game's **Chat Screen** binding to enter compose mode.
Hover over **Faction**, **Global** and **Nearby** for their names and status.
Press **Enter** to send. Escape or a successful send returns input to gameplay.
With Side Chat enabled, **Shift+Enter** still
opens the stock HUD chat by default, including Keen's chat commands.

Up to two unread whisper senders appear beside the gray divider. Each tile uses
the player's avatar or initials. Select an avatar to read and reply. Once all
pending messages from that sender have been displayed in a focused transcript,
their avatar leaves the unread group. A fresh whisper can bring it back.
A different sender's arrival preserves the active recipient and draft. The
recipient stays named above the composer. Leaving compose mode saves the
recipient and draft for the next visit.

Open **Terminal → Comms** for complete conversations and unread senders beyond
the two quick slots.

### Nearby delivery

Nearby is available when the optional **Better Nearby Chat** companion is loaded
on a Magnetar CoreCLR dedicated server. The server measures distance between
live player-controlled entities and sends to players within 1 km in the same
server session, including the sender. Nearby respects chat mutes and player
block lists and delivers within the same multiplayer service. Players using
Better Terminal see a separate Nearby transcript. Players using stock Comms
see a `[Nearby]` message through Keen's endpoint-addressed chat event.

Install the companion as a Magnetar DevFolder source using
[BetterNearbyChat.xml](../BetterNearbyChat.xml). Enable it in the server profile
and restart the server. Ordinary dedicated servers, peer-hosted games and
single-player sessions show Nearby as unavailable. On a cluster, Nearby's
range applies within the connected server's world.

## GPS sharing

A message with GPS coordinates can give away the place of a base or a ship.
Comms settings have a rule for Global chat and another for Faction chat:

| Rule | A message with GPS coordinates |
|---|---|
| Allow | Is sent like any other message. |
| Deny | Is not sent. A warning tells you to remove the coordinates or choose another conversation. |
| Confirm | Opens a dialog showing the message with its coordinates highlighted. **Yes** sends it, **No** keeps it as a draft. |

![GPS sharing rules in Comms settings](CommsSettings.png "Comms settings")

![Confirming a message with GPS coordinates](CommsGpsConfirm.png "GPS confirmation")

Both are on **Confirm** by default. Faction chat has a rule too, because a
faction can be wide enough that not every member should know your coordinates,
like a public faction all players of a server join. Private conversations are
never restricted.

The GPS sharing rules also apply when using a stock chat screen while either
enhanced surface is enabled.

In Better Terminal settings, the **Comms** section has separate switches for
**Enhanced Terminal Comms** and **Side Chat**. Turning either one off restores
the corresponding stock screen. Local history tracking pauses when both are
off. Existing transcript files remain available after re-enabling either
surface. **Side Chat background (%)** adjusts the gameplay transcript backdrop
from transparent to opaque and defaults to 10%.

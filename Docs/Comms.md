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

Use the game's **Chat Screen** binding in gameplay to open Side Chat. The
transcript uses the stock HUD's transparent treatment and Enhanced Comms
message colors. The compose field uses the native textbox backdrop and follows
HUD background opacity. Hover over the **Faction**, **Global**, **Nearby** and
**Direct** icons to see their names and current state. Press Escape or the close
icon to return to the game. **Shift+Enter** opens the stock HUD chat by default,
including Keen's chat commands.

An incoming whisper shows a brief, passive HUD notice. When Side Chat is open,
up to two avatars appear next to the channel icons. The active recipient keeps
a slot and is named above the draft. The other slots show recent unread senders.
Initials stand in for missing or invalid avatars. The Direct envelope opens an
inbox for every waiting sender, including those beyond the two slots.

Switching away removes the visited recipient's avatar. A new whisper from the
same player adds it to the unread buffer again. Incoming whispers leave the
selected recipient and draft intact. Closing Side Chat pauses composition.
Reopening restores the selected recipient and draft, even if another whisper
arrived during gameplay. Drafts stay with their recipient for that session.
Open **Terminal → Comms** to revisit the complete Enhanced Comms history.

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

The rules also apply to messages sent from the stock HUD chat.

Uncheck **Enhanced Comms** in Better Terminal settings to restore stock
Comms and its native shortcuts. This also pauses the enhanced chat's local
history tracking. Existing transcript files remain available if you re-enable
the feature.

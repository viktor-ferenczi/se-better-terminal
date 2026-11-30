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

Use the game's **Chat Screen** binding in gameplay to open the compact Side Chat
panel. Choose **Faction**, **Global**, **Nearby** or **Direct**. Press Escape or
the panel's close button to return to the game. **Shift+Enter** opens the stock
HUD chat by default, including Keen's chat commands.

An incoming whisper adds its sender to one of two Direct slots and shows a brief
HUD notification during gameplay. The **Direct** count shows unread conversations.
Choose a slot or a sender in **Inbox** to reply. The composer shows the recipient
and keeps a separate draft for each channel and player. A new whisper leaves the
current selection and draft in place. Dismiss a slot with its close button. The
Inbox keeps session conversations, including unread senders whose slots were
dismissed or replaced. Terminal → Comms remains available for the full transcript.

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

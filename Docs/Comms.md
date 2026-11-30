# Comms

Better Terminal enhances the native **Comms** tab with a searchable player
directory, private conversations, transcript search and copy, and optional
local history for each server and account. It uses the game's Global, Faction,
and private chat delivery.

![Enhanced Comms](Comms.png "Enhanced Comms")

The game's **Chat Screen** binding opens enhanced Comms. **Shift+Enter**
opens the stock HUD chat by default. With **Open direct messages with
Interact** enabled, a reachable player gets the game's yellow interaction
outline. Press the game's Interact binding to open their private conversation.
Comms settings choose the opening view, send shortcut, transcript
layout, GPS sharing and local history. Enter is the send default for fresh
settings. If you used standalone Better Chat, disable that plugin and keep
your existing chat settings and history.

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

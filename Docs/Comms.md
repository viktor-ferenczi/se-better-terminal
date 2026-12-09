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
Comms settings choose the full view's opening conversation, transcript layout,
GPS sharing, local history, the send shortcut and which Side Chat tabs show
server messages. Side Chat's window style and opacity are in Better Terminal's
**Side Chat Appearance** settings. Enter is the send default for
fresh settings. If you used standalone Better Chat, disable that plugin and keep
your existing chat settings and history.

## Side Chat

Side Chat stays on the gameplay HUD and shows the most recently selected public
channel. Outside compose mode the buttons show only while a whisper
or a tab other than the selected one has unread messages. Its transcript covers the stock HUD chat at the same size, with the
channel buttons in a row above it. Use the game's **Chat Screen** binding to
enter compose mode. Hold **Ctrl** with that binding to open
**Terminal → Comms** directly on the current conversation. With
**Better Quick Chat** off and **Better Comms** on, Ctrl with that binding
still opens **Terminal → Comms**, and the binding alone opens the stock chat.
Hover over **Global**, **Faction** and **Nearby** for their names and status.
A cyan border marks a channel tab with unread messages, unless it is the
selected tab, whose messages are already on screen. The border clears after
those rows are visible in the focused composer. The passive HUD leaves them
unread.
Press **Enter** or click the paper plane to send. In the Side Chat composer,
**Shift+Enter** inserts a line break and **Ctrl+Enter** opens **Terminal → Comms**.
**Ctrl+PageUp** and **Ctrl+PageDown** cycle the channel tabs only and wrap at the
ends. From a Direct conversation, cycling starts from the last public tab.
The editor shows the line at the caret and keeps the full draft with its
conversation. Up and Down recall the last 20 messages and commands sent from
Side Chat, as in the stock chat. In a draft of several lines they move between
its lines first. After a send the composer stays open on the same tab, ready
for the next message. Enter on an empty input returns to gameplay and leaves
the messages up until they fade. Escape returns to gameplay and hides them
until the next message. A yellow border marks the selected tab.
From gameplay, **Shift+Enter** still opens the stock HUD chat by default,
including Keen's chat commands.
Mods see the open composer as the chat input, like the stock chat: Text HUD
API's mod menu opens with **F2**, and mod key bindings stay quiet while you type.

Each Side Chat tab shows its own channel. Global also shows everything else
the stock HUD chat would: messages from the server, mods, scripts and the game
itself, which never count as unread. Faction and Nearby show the notices of
mods, scripts and the game, but leave out what the server sends, like chat
relayed from Discord or other servers and broadcast controller messages, so
a busy server does not bury the faction's talk. Turn on **Server messages in
every tab** in Comms settings to show those in Faction and Nearby as well.
Whispers show only the conversation and the replies to commands sent from it. A reply to a command you sent (one that starts with `!` or `/`) shows
right below the command, in the conversation you sent it to, instead. Servers
do not mark their replies, so Side Chat takes any such message that arrives
within 10 seconds of your latest command as its reply. The same replies appear
below the command in **Terminal → Comms**, where the other server messages stay
in Global.

By default the Side Chat transcript uses the stock shadowed-text look. Turn on
**Side Chat window** in Better Terminal's **Side Chat Appearance** settings to
draw the passive transcript and the open composer on a semi-transparent window
instead; **Window opacity** sets how much of the game shows through. The window
fades with the passive transcript. The window is off by default; its opacity
slider spans 20% to 100%.

Turn on **Enable resizing**, then drag the left, right, top or bottom edge of
the open Side Chat to resize it. Its position and size are saved. **Show window
border** turns the border off; **Window background**, **Window border** and
**Scrollbar** set their colors. **Rounded corners** switches the window to rounded
corners. Resizing is off by default; rounded corners are on by default.

**History messages** sets how many recent messages Side Chat keeps in the
transcript; the default is 192.

Commands work in every Side Chat tab. Mods see them first, as in the stock
chat. A command sent from Nearby or a whisper goes to the server alone, never
to the other players, so it also works when nobody is in range.

Players appear beside the gray divider, up to seven: the senders of unread
whispers and everyone a Nearby message would reach. Tiles keep the order they
appeared in, so a new whisper never moves them. Each tile uses the player's
avatar or initials. Select one to read and reply. A cyan border around a
tile marks unread whispers. It goes away once all pending messages
from that sender have been displayed in a focused transcript, and a sender
who is out of Nearby range then leaves the strip. A fresh whisper can bring
them back. **Tab** and **Shift+Tab** step through the channel tabs and the
listed players, and wrap at the ends.
A different sender's arrival preserves the active recipient and draft. The
recipient stays named above the composer, where a status message replaces
it while there is one. Leaving compose mode saves the
recipient and draft for the next visit.

Enable **Quick Reply** in Better Terminal settings to open a
private reply with **Chat Screen**. At each opening Side Chat selects the most
recent still-online player who sent you a Global, Faction or Private message
in the current session. If none is eligible, it opens with no recipient and
waits for you to select a channel or pending whisper. Incoming chat leaves an
open composer on its current recipient and preserves drafts per conversation.
With the option off, **Chat Screen** starts on Global in a fresh session and
reopens the last Side Chat conversation during that session.
While whispers are unread, **Chat Screen** opens on the sender of the latest
one instead, with either setting.

Open **Terminal → Comms** for complete conversations and unread senders beyond
the quick slots.

### Nearby delivery

Quick Chat whispers reach players within 200 m of your controlled entity and
players in radio contact with your character, through antennas and relays.
Nearby submits one native Private whisper to each of them when you press
Enter, and the player tiles list the same people. A direct whisper to someone
outside that reach is refused in Quick Chat; reply from **Terminal → Comms**,
where anyone online can be whispered, as in the stock game. Reach is judged
from what your client knows. Player positions may be missing or delayed by
replication, and a player without a usable position counts only through
radio contact. If nobody qualifies, the draft
stays in the composer with an explanation.

Recipients see an ordinary whisper from you in stock chat, and replies come
back as Direct whispers. Nearby shows one local row per submitted batch. Each
recipient's native echo stays in its own Private conversation. The game
handles mutes, blocks, cross-service permissions and server anti-spam, so some
whispers in a batch may be filtered. The client gets no delivery confirmation
and leaves any retry to the player.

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

Side Chat and the stock chat surfaces use the same Global policy while
**Better Comms** is on. Side Chat can send Global normally when
that switch is off. Faction retains its own policy while either enhanced
surface is active. Private and Nearby whispers use the game's native Private
route.

In Better Terminal settings, the **Chat** section has separate switches for
**Better Comms** and **Better Quick Chat**. Turning either one off restores
the corresponding stock screen. Local history tracking pauses when both are
off. Existing transcript files remain available after re-enabling either
surface. With **Quick Whisper** on, Interact while looking at a reachable
player opens their private draft in Better Quick Chat. Ctrl+Interact opens
Terminal → Comms with that player selected when available in its roster.
When Better Quick Chat is off, either binding opens Better Comms if enabled.
With both surfaces off or without a reachable player, Interact works as usual.

With **Side Chat window** off, the Side Chat backdrop is fixed at 10%, the
previous default. It shows only in compose mode, from the strip to the bottom
of the compose row. The closed panel has no backdrop, like the stock chat, and
relies on shadowed text. With the window on, the passive transcript and the
open composer use the semi-transparent window at the configured opacity, and
the transcript text has no shadow. The text and icon foregrounds draw at their normal opacity
once the screen transition settles. The channel button backgrounds and
composer use the game's HUD background opacity, with the composer's native
textbox textures.

Keen's stock transcript has no backdrop and uses shadowed text. Its fade
starts after ten seconds without an update. Keeping stock compose open refreshes
that timer, and its textbox draws the native texture at the screen's
transition alpha. The passive Side Chat transcript fades the same way, after the
same time without a message or use of the composer. The buttons that mark
unread messages stay.

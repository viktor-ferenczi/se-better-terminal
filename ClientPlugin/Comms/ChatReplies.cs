using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Game.Gui;

namespace ClientPlugin.Comms;

// Messages that only the HUD shows, commands the player sent and the replies to them.
internal sealed partial class ChatState
{
    private const int HudLimit = 140;
    private static readonly ConcurrentQueue<(string Author, string Text)> hudInbox = new();

    // Set while the game shows a message that also goes into its chat history.
    [ThreadStatic]
    internal static int RecordingHistory;

    private readonly List<ChatEntry> hud = new();
    private readonly CommandReplies replies = new();
    private int lastActivity;

    // Survives worlds, like the game's own chat input history.
    internal ChatInputHistory SentInputs { get; } = new();

    // Game time since the last message or the last use of Side Chat, for the HUD fade.
    internal int IdleMilliseconds => MySandboxGame.TotalGamePlayTimeInMilliseconds - lastActivity;

    internal void Touch() => lastActivity = MySandboxGame.TotalGamePlayTimeInMilliseconds;

    // Called for every message the game adds to the HUD chat, on any thread.
    internal static void QueueHud(string author, string text)
    {
        if (RecordingHistory == 0 && !string.IsNullOrEmpty(text))
            hudInbox.Enqueue((author, text));
    }

    private void ResetReplies()
    {
        hud.Clear();
        replies.Clear();
        while (hudInbox.TryDequeue(out _)) { }
        Touch();
    }

    private void CollectHudMessages()
    {
        while (hudInbox.TryDequeue(out var message))
            AddHud(message.Author, message.Text);
    }

    private void AddHud(string author, string text)
    {
        if (session == null || OwnIdentity == 0)
            return;
        var now = DateTime.UtcNow;
        // The game echoes a command it runs. The command's own row shows it already.
        if (author == LocalPlatformName && replies.IsLocalEcho(text, now))
            return;
        var entry = new ChatEntry
        {
            IsHud = true,
            Channel = ChatChannel.GlobalScripted,
            Author = string.IsNullOrEmpty(author) ? "System" : author,
            Text = text,
            Timestamp = now,
        };
        hud.Add(entry);
        if (hud.Count > HudLimit)
            hud.RemoveAt(0);
        replies.TryPair(entry);
        Touch();
        Revision++;
    }

    // Remembers a command the player sent, so its replies can show below it.
    // Servers usually do not send commands back, so the local copy is the row.
    internal void NoteCommand(ChatChannel channel, long target, string text)
    {
        var own = OwnIdentity;
        if (own == 0 || !CommandReplies.IsCommand(text))
            return;
        replies.Remember(
            new ChatEntry
            {
                IsLocal = true,
                Channel = channel,
                Sender = own,
                Target = channel == ChatChannel.Global ? 0 : target,
                Text = text,
                Author = PlayerName(own),
                Timestamp = DateTime.UtcNow,
            }
        );
        Touch();
        Revision++;
    }

    // A Side Chat tab: null is Nearby. Like the stock HUD chat, it also shows
    // every system message that is not a reply to a command in another tab.
    internal IEnumerable<ChatEntry> SideConversation(ChatChannel? channel, long target)
    {
        if (channel.HasValue)
            return Thread(channel.Value, target, sideChat: true);
        return nearby
            .Concat(
                Entries()
                    .Concat(hud)
                    .Where(entry => entry.IsSystem && replies.CommandOf(entry) == null)
            )
            .OrderBy(entry => entry.Timestamp);
    }

    private IEnumerable<ChatEntry> Thread(ChatChannel channel, long target, bool sideChat)
    {
        var ordered = Entries()
            .Concat(hud)
            .Concat(replies.Commands)
            .Where(entry => Belongs(entry))
            .OrderBy(entry => entry.Timestamp)
            .ToList();
        return replies.Arrange(ordered);

        bool Belongs(ChatEntry entry)
        {
            if (replies.CommandOf(entry) is { } command)
                return InConversation(command, channel, target);
            if (entry.IsLocal)
                return InConversation(entry, channel, target);
            if (entry.IsSystem && sideChat)
                return true;
            return !entry.IsHud && InConversation(entry, channel, target);
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Networking;
using Sandbox.Game.Gui;
using Sandbox.Game.Multiplayer;
using Sandbox.ModAPI;
using VRage.Network;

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

    // Escape hides the HUD transcript until the next message or use of Side Chat.
    internal bool TranscriptHidden { get; private set; }

    internal void HideTranscript() => TranscriptHidden = true;

    internal void Touch()
    {
        lastActivity = MySandboxGame.TotalGamePlayTimeInMilliseconds;
        TranscriptHidden = false;
    }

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
    // channel null is Side Chat's Nearby tab.
    internal void NoteCommand(ChatChannel? channel, long target, string text)
    {
        var own = OwnIdentity;
        if (own == 0 || !CommandReplies.IsCommand(text))
            return;
        replies.Remember(
            new ChatEntry
            {
                IsLocal = true,
                IsNearby = channel == null,
                Channel = channel ?? ChatChannel.Private,
                Sender = own,
                Target = channel switch
                {
                    ChatChannel.Global => 0,
                    null => own,
                    _ => target,
                },
                Text = text,
                Author = PlayerName(own),
                Timestamp = DateTime.UtcNow,
            }
        );
        Touch();
        Revision++;
    }

    // A Side Chat tab: null is Nearby. Global also shows every system message
    // that is not a reply to a command in another tab, as the stock HUD chat
    // does. Faction and Nearby show the ones only this client sees, mod and
    // script notices, and the server's only with ServerMessagesInEveryTab:
    // relayed chat arrives as those. A whisper shows only the replies to its
    // own commands.
    internal IEnumerable<ChatEntry> SideConversation(ChatChannel? channel, long target)
    {
        if (channel.HasValue)
            return Thread(channel.Value, target, sideChat: true);
        var ordered = nearby
            .Concat(replies.Commands.Where(command => command.IsNearby))
            .Concat(
                Entries()
                    .Concat(hud)
                    .Where(entry =>
                        entry.IsSystem
                        && (
                            replies.CommandOf(entry) is { } command
                                ? command.IsNearby
                                : InEveryTab(entry)
                        )
                    )
            )
            .OrderBy(entry => entry.Timestamp)
            .ToList();
        return replies.Arrange(ordered);
    }

    private bool InEveryTab(ChatEntry entry) => entry.IsHud || Options.ServerMessagesInEveryTab;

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
                return !command.IsNearby && InConversation(command, channel, target);
            if (entry.IsLocal)
                return !entry.IsNearby && InConversation(entry, channel, target);
            // Other system messages: all in Global, some in Faction (InEveryTab),
            // none in a whisper, which shows only replies to its own commands.
            if (entry.IsSystem && sideChat)
                return channel == ChatChannel.Global
                    || channel == ChatChannel.Faction && InEveryTab(entry);
            return !entry.IsHud && InConversation(entry, channel, target);
        }
    }

    // A command from Side Chat goes to mods first, as the stock chat sends it.
    // Global and Faction send what the mods leave on their channel. From Nearby
    // or a whisper it goes to the server alone, as a whisper to yourself: the
    // server's command handlers see it, and no other player gets the text.
    internal bool SendCommand(
        ChatChannel? channel,
        long target,
        string text,
        out string error,
        bool protectGlobalGps
    )
    {
        text = CommandReplies.ForSending(text);
        if (channel is ChatChannel.Global or ChatChannel.Faction)
            return Send(
                channel.Value,
                target,
                text,
                out error,
                chatCommands: false,
                protectGlobalGps: protectGlobalGps
            );
        error = null;
        if (text.Length > TextLimit)
        {
            error = "Messages can contain up to 200 characters.";
            return false;
        }
        var player = session?.LocalHumanPlayer;
        if (player == null || !CanSend(ChatChannel.Global, 0))
        {
            error = "Text chat is unavailable.";
            return false;
        }

        NoteCommand(channel, target, text);
        var sendToOthers = true;
        MyAPIUtilities.Static.EnterMessage(player.Id.SteamId, text, ref sendToOthers);
        if (sendToOthers)
            SendServerCommand(text);
        return true;
    }

    // Whisper commands to ourselves so the server can handle them without
    // sending the text to the other player.
    private void SendServerCommand(string text)
    {
        if (MyMultiplayer.Static == null)
            return;

        // The static send skips the client's own copy, which would open a
        // whisper conversation with yourself.
        var message = new ChatMsg
        {
            Text = text,
            Author = Sync.MyId,
            Channel = (byte)ChatChannel.Private,
            TargetId = OwnIdentity,
            CrossChatEnabled = MyGameService.Networking.Chat.IsCrossTextChatAvailable,
        };
        MyMultiplayerBase.SendChatMessage(ref message);
    }
}

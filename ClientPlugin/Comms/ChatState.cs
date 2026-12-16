using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using HarmonyLib;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Networking;
using Sandbox.Game.GameSystems.Chat;
using Sandbox.Game.Gui;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using VRage.FileSystem;
using VRage.Game.ModAPI;
using VRage.GameServices;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Comms;

public enum OpeningView
{
    Latest,
    Global,
    Faction,
    RememberLast,
}

public enum GpsSharing
{
    Allow,
    Deny,
    Confirm,
}

public enum Presence
{
    Online,
    Offline,
    Unknown,
}

public sealed class ChatOptions
{
    public OpeningView Opening { get; set; } = OpeningView.Latest;
    public bool CtrlEnter { get; set; }
    public bool CompactTranscript { get; set; }
    public bool ShowUnreadDots { get; set; } = true;
    public GpsSharing GlobalGps { get; set; } = GpsSharing.Confirm;
    public GpsSharing FactionGps { get; set; } = GpsSharing.Confirm;
    public bool DirectMessageWithInteract { get; set; } = true;

    // Off: Side Chat shows the messages the server sends (relayed chat,
    // broadcast controllers) in Global only, not in Faction and Nearby.
    public bool ServerMessagesInEveryTab { get; set; }
    private MyKeys? quickChatKey;

    public MyKeys QuickChatKey
    {
        get => quickChatKey ?? (LegacyQuickChatKey == MyKeys.T ? MyKeys.Enter : LegacyQuickChatKey);
        set => quickChatKey = value;
    }

    // StockKey was written even when the old default was never edited.
    [XmlElement("StockKey")]
    public MyKeys LegacyQuickChatKey { get; set; } = MyKeys.T;

    public bool ShouldSerializeLegacyQuickChatKey() => false;

    public List<string> LoggedScopes { get; set; } = new();
    public List<RememberedView> Remembered { get; set; } = new();
}

public sealed class RememberedView
{
    public string Scope { get; set; }
    public ChatChannel Channel { get; set; }
    public long Target { get; set; }
}

public sealed class ChatEntry
{
    public ChatChannel Channel { get; set; }
    public long Sender { get; set; }
    public long Target { get; set; }
    public string Text { get; set; }
    public string Author { get; set; }
    public DateTime Timestamp { get; set; }
    internal bool IsNearby { get; set; }

    // Shown on the HUD only, by a mod, a script or the game: not in the chat history.
    internal bool IsHud { get; set; }

    // A command as sent by the local player, kept until the server sends it back.
    internal bool IsLocal { get; set; }

    // Not written by a player: server, mod, script and game messages.
    internal bool IsSystem =>
        IsHud
        || Channel == ChatChannel.GlobalScripted
        || Channel == ChatChannel.BroadcastController;
}

internal sealed class ChatPlayer
{
    internal long Id { get; set; }
    internal string Name { get; set; }
    internal string Faction { get; set; }
    internal string FactionName { get; set; }
    internal long FactionId { get; set; }
    internal Presence Status { get; set; }
    internal double? Distance { get; set; }
}

// Kept apart from ChatState, so it works without a running game.
internal static class GpsText
{
    private static readonly Regex Pattern = new(
        @"GPS:[^:]{0,32}:[\d\.-]*:[\d\.-]*:[\d\.-]*:(?:#[A-Fa-f0-9]{6}(?:[A-Fa-f0-9]{2})?:)?"
    );

    // Start and length of each GPS coordinate in the text.
    internal static IEnumerable<(int Start, int Length)> Spans(string text) =>
        Pattern.Matches(text).Cast<Match>().Select(match => (match.Index, match.Length));
}

internal sealed partial class ChatState
{
    private const int SavedLimit = 4000;
    internal const int TextLimit = 200;
    private static readonly AccessTools.FieldRef<object, MyGameServerItem> ServerItem =
        AccessTools.FieldRefAccess<MyGameServerItem>(
            AccessTools.TypeByName("Sandbox.Engine.Multiplayer.MyMultiplayerClient"),
            "<Server>k__BackingField"
        );
    private readonly string directory = Path.Combine(MyFileSystem.UserDataPath, "BetterChat");
    private readonly List<ChatEntry> live = new();
    private readonly List<ChatEntry> nearby = new();
    private readonly HashSet<ChatEntry> unread = new();
    private readonly Dictionary<(ChatChannel Channel, long Target), DateTime> lastViewed = new();
    private List<ChatEntry> saved = new();
    private readonly HashSet<MyUnifiedChatItem> native = new();
    private readonly ChatAvatars avatars = new();
    private MySession session;
    private MyMultiplayerBase connection;
    private MyUnifiedChatHistory history;
    private string scope;
    private ulong account;
    private DateTime nextFlush;
    private DateTime nextCollect;
    private readonly List<MyUnifiedChatItem> nativeSnapshot = new();
    private int clearIndex;
    private bool nativeSeeded;
    private bool dirty;

    internal ChatState() => Options = Load<ChatOptions>(OptionsPath) ?? new ChatOptions();

    internal ChatOptions Options { get; }
    internal SideChatSession SideChat { get; private set; } = new();
    internal IReadOnlyList<ChatEntry> Nearby => nearby;
    internal bool HasUnreadNearby => nearby.Exists(unread.Contains);
    internal int Revision { get; private set; }
    internal bool CanPersist => scope != null;
    internal bool LogsEnabled => CanPersist && Options.LoggedScopes.Contains(scope);
    internal DateTime? OldestLive => live.Count == 0 ? (DateTime?)null : live[0].Timestamp;
    internal int LiveCount => live.Count;
    internal long OwnIdentity => session?.LocalPlayerId ?? 0;
    internal IMyFaction Faction => session?.Factions.TryGetPlayerFaction(OwnIdentity);
    internal string ServerName =>
        MyMultiplayer.Static?.HostName ?? session?.Name ?? "Current world";

    private string OptionsPath => Path.Combine(directory, "Settings.xml");
    private string HistoryPath => Path.Combine(directory, scope + ".xml");

    internal static bool HasGps(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf("GPS:", StringComparison.Ordinal) < 0)
            return false;

        // Keen parses the coordinate prefix of ordinary and coloured GPS strings.
        var coordinates = Vector3D.Zero;
        return MyGpsCollection.ParseOneGPS(text, new StringBuilder(), ref coordinates);
    }

    internal static string GpsWarning(ChatChannel channel) =>
        $"{channel} GPS sharing is off. Remove the coordinates or choose another conversation.";

    // The rule for sending this text, and the channel it would go to.
    internal (GpsSharing Rule, ChatChannel Channel) GpsRule(
        ChatChannel channel,
        string text,
        bool chatCommands = false,
        bool protectGlobalGps = true
    )
    {
        if (!HasGps(text))
            return (GpsSharing.Allow, channel);

        if (chatCommands)
        {
            // The HUD's channel commands can send their argument as chat. The
            // terminal's vanilla composer bypasses these command handlers.
            var first = text.Split(
                new[] { ' ', '\r', '\n' },
                2,
                StringSplitOptions.RemoveEmptyEntries
            )[0];
            if (first == "/g")
                channel = ChatChannel.Global;
            else if (first == "/f")
                channel = ChatChannel.Faction;
            else if (first == "/w")
                channel = ChatChannel.Private;
        }
        var rule = channel switch
        {
            ChatChannel.Global when protectGlobalGps => Options.GlobalGps,
            ChatChannel.Faction => Options.FactionGps,
            _ => GpsSharing.Allow,
        };
        return (rule, channel);
    }

    internal static void NotifyGpsBlocked(ChatChannel channel) =>
        MyHud.Notifications.Add(
            new MyHudNotification(MyStringId.GetOrCompute(GpsWarning(channel)), 4500, "Red")
        );

    // Asks before a message with coordinates goes out, with the coordinates highlighted.
    internal static void ConfirmGps(string text, ChatChannel channel, Action send)
    {
        var intro = $"This message shares GPS coordinates in {channel} chat:\n\n";
        const string question = "\n\nSend it?";
        MyGuiScreenMessageBox Create(Vector2? size) =>
            MyGuiSandbox.CreateMessageBox(
                MyMessageBoxStyleEnum.Info,
                MyMessageBoxButtonsType.YES_NO,
                new StringBuilder(intro + text + question),
                new StringBuilder("Share GPS coordinates?"),
                callback: result =>
                {
                    if (result == MyGuiScreenMessageBox.ResultEnum.YES)
                        send();
                },
                focusedResult: MyGuiScreenMessageBox.ResultEnum.NO,
                size: size
            );

        // The stock box has no room for the longest message between its caption and buttons.
        var box = Create(Create(null).Size + new Vector2(0f, 0.2f));
        var body = box.Controls.OfType<MyGuiControlMultilineText>().First();
        var font = body.Font;
        var scale = body.TextScale;
        var plain = Vector4.One;
        var highlight = Color.Yellow.ToVector4();
        body.Clear();
        body.AppendText(intro, font, scale, plain);
        var position = 0;
        foreach (var (start, length) in GpsText.Spans(text))
        {
            body.AppendText(text.Substring(position, start - position), font, scale, plain);
            body.AppendText(text.Substring(start, length), font, scale, highlight);
            position = start + length;
        }
        body.AppendText(text.Substring(position) + question, font, scale, plain);
        MyGuiSandbox.AddScreen(box);
    }

    internal bool Send(
        ChatChannel channel,
        long target,
        string draft,
        out string feedback,
        bool chatCommands = true,
        bool protectGlobalGps = true,
        bool noteCommand = true
    )
    {
        feedback = null;
        if (string.IsNullOrWhiteSpace(draft))
            return false;
        draft = CommandReplies.ForSending(draft);
        if (draft.Length > TextLimit)
        {
            feedback = "Messages can contain up to 200 characters.";
            return false;
        }
        var gps = GpsRule(channel, draft, chatCommands, protectGlobalGps);
        if (gps.Rule == GpsSharing.Deny)
        {
            feedback = GpsWarning(gps.Channel);
            return false;
        }
        var canSend =
            !chatCommands && channel == ChatChannel.Private
                ? CanSideWhisper(target)
                : CanSend(channel, target);
        if (!canSend)
        {
            feedback = "This conversation is unavailable.";
            return false;
        }

        if (noteCommand)
            NoteCommand(channel, target, draft);
        var player = session.LocalHumanPlayer;
        var chat = session.ChatSystem;
        if (chatCommands && chat.CommandSystem.CanHandle(draft))
        {
            MyHud.Chat.ShowMessage(player.PlatformDisplayName, draft);
            chat.CommandSystem.Handle(draft);
            return true;
        }

        var sendToOthers = true;
        if (chatCommands || channel != ChatChannel.Private)
            MyAPIUtilities.Static.EnterMessage(player.Id.SteamId, draft, ref sendToOthers);
        if (!sendToOthers)
        {
            // The mod may have run a command or sent its own copy.
            if (chatCommands && !CommandReplies.IsCommand(draft))
                feedback = "A mod handled this text. Press Up to recall it.";
            return true;
        }

        if (chatCommands && channel == ChatChannel.Private && CommandReplies.IsCommand(draft))
            SendServerCommand(draft);
        else if (MyMultiplayer.Static is { } multiplayer)
            multiplayer.SendChatMessage(draft, channel, target);
        else
            MyHud.Chat.ShowMessageColoredSP(draft, channel, target);
        return true;
    }

    internal bool CanSend(ChatChannel channel, long target)
    {
        if (session?.LocalCharacter == null || MyMultiplayer.Static?.IsTextChatAvailable == false)
            return false;

        return channel switch
        {
            ChatChannel.Faction => target != 0 && Faction?.FactionId == target,
            ChatChannel.Private => target != 0
                && MyMultiplayer.Static != null
                && session.Players.IsPlayerOnline(target),
            _ => true,
        };
    }

    internal void Update(bool forceHistory = false)
    {
        var current = MySession.Static;
        var currentHistory = current?.ChatSystem?.ChatHistory;
        var currentAccount = current?.LocalHumanPlayer?.Id.SteamId ?? 0;
        var currentConnection = MyMultiplayer.Static;
        if (
            !ReferenceEquals(session, current)
            || !ReferenceEquals(history, currentHistory)
            || account != currentAccount
            || !ReferenceEquals(connection, currentConnection)
        )
        {
            Flush();
            Detach();
            connection = currentConnection;
            if (connection != null)
                connection.ChatMessageReceived += OnMessage;
            session = current;
            history = currentHistory;
            account = currentAccount;
            scope = null;
            saved.Clear();
            live.Clear();
            unread.Clear();
            lastViewed.Clear();
            SideChat = new SideChatSession();
            nearby.Clear();
            ResetReplies();
            ResetHudReads();
            native.Clear();
            nativeSeeded = false;
            clearIndex = 0;
            Revision++;

            if (history != null && account != 0)
            {
                scope = GetScope(current, account);
                if (LogsEnabled)
                    saved = Load<List<ChatEntry>>(HistoryPath) ?? new List<ChatEntry>();

                forceHistory = true;
            }
        }
        if (history != null && account != 0 && (forceHistory || DateTime.UtcNow >= nextCollect))
            CollectNativeHistory();
        CollectHudMessages();

        if (avatars.Update())
            Revision++;

        if (dirty && DateTime.UtcNow >= nextFlush)
            Flush();
    }

    private void CollectNativeHistory()
    {
        nextCollect = DateTime.UtcNow.AddMilliseconds(500);
        var snapshot = nativeSnapshot;
        snapshot.Clear();
        history.GetCompleteHistory(ref snapshot);
        foreach (var item in snapshot)
        {
            if (item == null || !VisibleChannel(item.Channel) || !native.Add(item))
                continue;

            AddMessage(
                item.Channel,
                item.SenderId,
                item.TargetId,
                item.Text,
                item.CustomAuthor,
                item.Timestamp,
                nativeSeeded
            );
        }
        nativeSeeded = true;
    }

    private void OnMessage(
        ulong platformId,
        string text,
        ChatChannel channel,
        long target,
        ChatMessageCustomData? custom
    )
    {
        var own = OwnIdentity;
        var sender = custom?.SenderId is ulong identity
            ? (long)identity
            : session?.Players.TryGetIdentityId(platformId) ?? 0;
        if (
            !custom.HasValue
            && !string.IsNullOrWhiteSpace(text)
            && session == MySession.Static
            && own != 0
            && (
                channel == ChatChannel.Global
                || channel == ChatChannel.Faction && Faction?.FactionId == target
                || channel == ChatChannel.Private && target == own
            )
            && RemotePlayer(sender)?.Id.SteamId == platformId
        )
            SideChat.Arrived(sender, PlayerName(sender), channel == ChatChannel.Private);

        // Keen's HUD stores the normal multiplayer transcript. In a local transport
        // session without an active game service its handler exits before recording.
        if (MyGameService.IsActive || session == null || own == 0 || !VisibleChannel(channel))
            return;
        if (
            channel == ChatChannel.Private && sender != OwnIdentity && target != OwnIdentity
            || channel == ChatChannel.Faction && Faction?.FactionId != target
            || channel == ChatChannel.BroadcastController && target != OwnIdentity
        )
            return;

        var name = custom?.AuthorName;
        if (string.IsNullOrEmpty(name) && sender == 0)
            name = connection.GetMemberPlatformName(platformId);
        AddMessage(channel, sender, target, text, name, DateTime.UtcNow);
    }

    internal void OpenLatestSideReply() =>
        SideChat.OpenLatestReply(identity => RemotePlayer(identity) != null);

    private MyPlayer RemotePlayer(long identity)
    {
        var players = session?.Players;
        if (
            identity == 0
            || identity == OwnIdentity
            || players == null
            || players.IdentityIsNpc(identity)
            || !players.TryGetPlayerId(identity, out var id)
            || id.SteamId == 0
            || id.SteamId == account
            || id.SerialId != 0
            || !players.TryGetPlayerById(id, out var player)
            || player.Identity?.IdentityId != identity
        )
            return null;
        return player;
    }

    private void AddMessage(
        ChatChannel channel,
        long sender,
        long target,
        string text,
        string author,
        DateTime timestamp,
        bool countUnread = true
    )
    {
        var message = new ChatEntry
        {
            Channel = channel,
            Sender = sender,
            Target = target,
            Text = text ?? "",
            Author = string.IsNullOrEmpty(author) ? PlayerName(sender) : author,
            Timestamp =
                timestamp.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
                    : timestamp.ToUniversalTime(),
        };
        live.Add(message);
        // System messages are never unread: they would light up Global all the time.
        if (
            countUnread
            && sender != OwnIdentity
            && !message.IsSystem
            && ConversationKey(message).HasValue
        )
            unread.Add(message);
        if (countUnread)
        {
            if (message.IsSystem)
                replies.TryPair(message);
            Touch();
        }
        if (sender == OwnIdentity && sender != 0)
            ConfirmHudReply(message);
        Revision++;
        dirty |= LogsEnabled;
    }

    internal ChatEntry View(ChatChannel channel, long target)
    {
        var firstUnread =
            unread.Count == 0
                ? null
                : Conversation(channel, target).FirstOrDefault(unread.Contains);
        Visit(channel, target);
        MarkRead(channel, target);
        return firstUnread;
    }

    internal void Visit(ChatChannel channel, long target) =>
        lastViewed[(channel, target)] = DateTime.UtcNow;

    internal void MarkVisibleRead(
        IReadOnlyList<(ChatEntry Entry, float Top, float Bottom)> rows,
        float top,
        float bottom
    )
    {
        if (unread.Count == 0)
            return;
        var changed = false;
        foreach (var row in rows)
            if (row.Top >= top && row.Bottom <= bottom)
                changed |= unread.Remove(row.Entry);
        if (changed)
            Revision++;
    }

    internal void MarkRead(ChatChannel channel, long target)
    {
        if (unread.RemoveWhere(message => ConversationKey(message) == (channel, target)) != 0)
            Revision++;
    }

    internal bool HasSentSince(ChatChannel channel, long target, int start)
    {
        var own = OwnIdentity;
        return own != 0
            && live.Skip(start)
                .Any(message =>
                    message.Sender == own && ConversationKey(message) == (channel, target)
                );
    }

    internal void Detach()
    {
        if (connection != null)
            connection.ChatMessageReceived -= OnMessage;
        connection = null;
        avatars.Clear();
    }

    internal void Suspend()
    {
        Flush();
        Detach();
        session = null;
        history = null;
        SideChat = new SideChatSession();
        nearby.Clear();
    }

    internal void ReleaseRetiredAvatars() => avatars.Update();

    private static bool VisibleChannel(ChatChannel channel) =>
        channel == ChatChannel.Global
        || channel == ChatChannel.GlobalScripted
        || channel == ChatChannel.BroadcastController
        || channel == ChatChannel.Faction
        || channel == ChatChannel.Private;

    internal void AddNearby(long sender, string name, string text)
    {
        nearby.Add(
            new ChatEntry
            {
                IsNearby = true,
                Sender = sender,
                Author = name,
                Text = text,
                Timestamp = DateTime.UtcNow,
            }
        );
        Touch();
        if (nearby.Count > 140)
        {
            unread.Remove(nearby[0]);
            nearby.RemoveAt(0);
        }
        Revision++;
    }

    // A Comms conversation. Replies to a command follow the command; other
    // system messages stay in Global, without the HUD-only ones.
    internal IEnumerable<ChatEntry> Conversation(ChatChannel channel, long target) =>
        Thread(channel, target, sideChat: false);

    private bool InConversation(ChatEntry entry, ChatChannel channel, long target) =>
        channel switch
        {
            ChatChannel.Faction => entry.Channel == channel && entry.Target == target,
            ChatChannel.Private => entry.Channel == channel && Peer(entry, OwnIdentity) == target,
            _ => entry.Channel == ChatChannel.Global
                || entry.Channel == ChatChannel.GlobalScripted
                || entry.Channel == ChatChannel.BroadcastController,
        };

    internal HashSet<(ChatChannel Channel, long Target)> UnreadConversations()
    {
        var keys = new HashSet<(ChatChannel, long)>();
        foreach (var message in unread)
            if (ConversationKey(message) is { } key)
                keys.Add(key);
        return keys;
    }

    // The sender of the most recent whisper that is still unread, or 0.
    internal long LatestUnreadWhisper()
    {
        var senders = UnreadConversations()
            .Where(key => key.Channel == ChatChannel.Private)
            .Select(key => key.Target)
            .ToHashSet();
        return SideChat.Recents.FirstOrDefault(senders.Contains);
    }

    internal Dictionary<long, DateTime> PrivateLastMessages()
    {
        return Entries()
            .Where(entry => entry.Channel == ChatChannel.Private)
            .GroupBy(entry => Peer(entry, OwnIdentity))
            .Where(group => group.Key != 0)
            .ToDictionary(group => group.Key, group => group.Last().Timestamp);
    }

    internal DateTime PrivateLastAccessed(long peer) =>
        lastViewed.TryGetValue((ChatChannel.Private, peer), out var when)
            ? when
            : DateTime.MinValue;

    internal IEnumerable<(
        (ChatChannel Channel, long Target) Key,
        ChatEntry Message,
        int Unread
    )> Recents()
    {
        return Entries()
            .Select(entry => (Key: ConversationKey(entry), Message: entry))
            .Where(item => item.Key.HasValue)
            .GroupBy(item => item.Key.Value)
            .Select(group =>
            {
                var recent = group.Last().Message;
                var activity =
                    lastViewed.TryGetValue(group.Key, out var viewed) && viewed > recent.Timestamp
                        ? viewed
                        : recent.Timestamp;
                return (
                    Key: group.Key,
                    Message: recent,
                    Unread: group.Count(item => unread.Contains(item.Message)),
                    Activity: activity
                );
            })
            .OrderByDescending(item => item.Unread > 0)
            .ThenByDescending(item => item.Activity)
            .Select(item => (item.Key, item.Message, item.Unread));
    }

    private (ChatChannel Channel, long Target)? ConversationKey(ChatEntry entry)
    {
        if (entry.IsNearby)
            return null;
        if (entry.Channel == ChatChannel.Private)
        {
            var peer = Peer(entry, OwnIdentity);
            return peer == 0 ? null : (ChatChannel.Private, peer);
        }
        if (entry.Channel == ChatChannel.Faction)
            return entry.Target == Faction?.FactionId ? (ChatChannel.Faction, entry.Target) : null;
        return (ChatChannel.Global, 0);
    }

    internal static long Peer(ChatEntry entry, long own) =>
        entry.Sender == own ? entry.Target
        : entry.Target == own ? entry.Sender
        : 0;

    private IEnumerable<ChatEntry> Entries() =>
        Merge(saved, live).OrderBy(entry => entry.Timestamp);

    // Subtract a native occurrence one at a time so two identical sends remain two rows.
    private static IEnumerable<ChatEntry> Merge(
        IEnumerable<ChatEntry> older,
        IReadOnlyList<ChatEntry> current
    )
    {
        var copies = current
            .GroupBy(EntryKey)
            .ToDictionary(group => group.Key, group => group.Count());
        foreach (var entry in older)
        {
            var key = EntryKey(entry);
            if (copies.TryGetValue(key, out var count) && count > 0)
                copies[key] = count - 1;
            else
                yield return entry;
        }
        foreach (var entry in current)
            yield return entry;
    }

    private static (ChatChannel, long, long, long, string) EntryKey(ChatEntry entry) =>
        (entry.Channel, entry.Sender, entry.Target, entry.Timestamp.Ticks, entry.Text);

    internal string PlayerName(long id) =>
        session?.Players.TryGetIdentity(id)?.DisplayName ?? (id == 0 ? "System" : $"Player {id}");

    internal string LocalPlatformName => session?.LocalHumanPlayer?.PlatformDisplayName;
    internal string LocalSteamName => ChatAvatars.SteamOnline ? MyGameService.UserName : null;

    internal string InitialsTexture(Color color) => avatars.GetInitialsTexture(color);

    internal string Avatar(long identity, int tilePixels)
    {
        if (
            identity == 0
            || session == null
            || !ChatAvatars.SteamOnline
            || !session.Players.TryGetPlayerId(identity, out var player)
            || player.SerialId != 0
            || !session.Players.TryGetPlayerById(player, out _)
        )
            return null;

        var service =
            player.SteamId == account
                ? MyGameService.Service.ServiceName
                : connection?.GetMemberServiceName(player.SteamId);
        return service == "Steam" ? avatars.Get(player.SteamId, tilePixels) : null;
    }

    internal IEnumerable<ChatPlayer> Roster()
    {
        if (session == null)
            yield break;

        var players = session.Players;
        var online = players
            .GetOnlinePlayers()
            .Where(player => player.Id.SerialId == 0)
            .ToDictionary(player => player.Identity.IdentityId);
        var anchor = session.ControlledEntity?.Entity ?? session.LocalCharacter;
        foreach (var identity in players.GetAllIdentities())
        {
            var id = identity.IdentityId;
            if (id == OwnIdentity || players.IdentityIsNpc(id))
                continue;

            var mapped = players.TryGetPlayerId(id, out var platform);
            if (mapped && platform.SerialId != 0)
                continue;
            var isOnline = online.TryGetValue(id, out var player);
            var entity = player?.Controller.ControlledEntity?.Entity ?? player?.Character;
            var faction = session.Factions.TryGetPlayerFaction(id);
            yield return new ChatPlayer
            {
                Id = id,
                Name = identity.DisplayName,
                Faction = faction?.Tag,
                FactionName = faction?.Name,
                FactionId = faction?.FactionId ?? 0,
                Status =
                    isOnline ? Presence.Online
                    : mapped ? Presence.Offline
                    : Presence.Unknown,
                Distance =
                    entity != null && anchor != null
                        ? Vector3D.Distance(
                            entity.PositionComp.GetPosition(),
                            anchor.PositionComp.GetPosition()
                        )
                        : (double?)null,
            };
        }
    }

    internal void Remember(ChatChannel channel, long target)
    {
        if (scope == null || Options.Opening != OpeningView.RememberLast)
            return;

        var view = GetRemembered();
        if (view == null)
        {
            view = new RememberedView { Scope = scope };
            Options.Remembered.Add(view);
        }
        if (view.Channel == channel && view.Target == target)
            return;
        view.Channel = channel;
        view.Target = target;
        SaveOptions();
    }

    internal RememberedView GetRemembered() =>
        scope == null ? null : Options.Remembered.Find(entry => entry.Scope == scope);

    internal void SetLogging(bool enabled)
    {
        if (!CanPersist || enabled == LogsEnabled)
            return;
        if (enabled)
        {
            Options.LoggedScopes.Add(scope);
            saved = Load<List<ChatEntry>>(HistoryPath) ?? new List<ChatEntry>();
            dirty = true;
        }
        else
        {
            Flush();
            Options.LoggedScopes.Remove(scope);
            saved.Clear();
        }
        Revision++;
    }

    internal bool ClearSaved()
    {
        if (!CanPersist)
            return false;
        try
        {
            File.Delete(HistoryPath);
            saved.Clear();
            clearIndex = live.Count;
            dirty = false;
            Revision++;
            return true;
        }
        catch (IOException e)
        {
            Log(e);
        }
        catch (UnauthorizedAccessException e)
        {
            Log(e);
        }
        return false;
    }

    internal void Flush()
    {
        nextFlush = DateTime.UtcNow.AddSeconds(2);
        if (!dirty || !LogsEnabled)
            return;

        var messages = Merge(saved, live.Skip(clearIndex).ToArray())
            .OrderBy(entry => entry.Timestamp)
            .ToList();
        var bounded = messages.Skip(Math.Max(0, messages.Count - SavedLimit)).ToList();
        if (Save(HistoryPath, bounded))
            dirty = false;
    }

    internal bool SaveOptions() => Save(OptionsPath, Options);

    private static string GetScope(MySession world, ulong player)
    {
        string identifier;
        if (MyMultiplayer.Static is { } multiplayer)
        {
            var dedicated = AccessTools.TypeByName(
                "Sandbox.Engine.Multiplayer.MyMultiplayerClient"
            );
            if (dedicated?.IsInstanceOfType(multiplayer) == true)
            {
                var server = ServerItem(multiplayer);
                if (
                    server == null
                    || (server.SteamID == 0 && string.IsNullOrWhiteSpace(server.ConnectionString))
                )
                    return null;
                identifier =
                    "dedicated:"
                    + server.SteamID.ToString(CultureInfo.InvariantCulture)
                    + ":"
                    + server.ConnectionString;
            }
            else if (multiplayer.ServerId != 0 && multiplayer.LobbyId != 0)
                identifier =
                    "lobby:"
                    + multiplayer.ServerId.ToString(CultureInfo.InvariantCulture)
                    + ":"
                    + multiplayer.LobbyId.ToString(CultureInfo.InvariantCulture);
            else
                return null;
        }
        else if (!string.IsNullOrWhiteSpace(world.CurrentPath))
            identifier = "offline:" + Path.GetFullPath(world.CurrentPath);
        else
            return null;

        using var sha = SHA256.Create();
        var input =
            MySession.GameServiceName
            + "|"
            + player.ToString(CultureInfo.InvariantCulture)
            + "|"
            + identifier;
        return BitConverter
            .ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(input)))
            .Replace("-", "")
            .ToLowerInvariant();
    }

    private static T Load<T>(string path)
        where T : class
    {
        try
        {
            if (!File.Exists(path))
                return null;
            using var stream = File.OpenRead(path);
            return new XmlSerializer(typeof(T)).Deserialize(stream) as T;
        }
        catch (IOException e)
        {
            Log(e);
        }
        catch (UnauthorizedAccessException e)
        {
            Log(e);
        }
        catch (InvalidOperationException e)
        {
            Log(e);
        }
        return null;
    }

    private static bool Save<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + ".tmp";
            using (var stream = File.Create(temporary))
                new XmlSerializer(typeof(T)).Serialize(stream, value);
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
            return true;
        }
        catch (IOException e)
        {
            Log(e);
        }
        catch (UnauthorizedAccessException e)
        {
            Log(e);
        }
        catch (InvalidOperationException e)
        {
            Log(e);
        }
        return false;
    }

    private static void Log(Exception error) =>
        MyLog.Default.WriteLine("[Better Chat] " + error.Message);
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Sandbox.Game.Gui;
using Sandbox.Game.Screens.Helpers;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage;
using VRage.Game;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using static ClientPlugin.Comms.CommsSurface;

namespace ClientPlugin.Comms;

internal sealed partial class CommsPage
{
    private const float Width = 1066;
    private const float Bottom = 608;
    private const float Rail = 342;
    private const float Divider = 364;
    private const float RightStart = 386;
    private const float Right = Width - RightStart;
    private const float HistoryTop = 87;
    private const float SearchWidth = 231;
    private const float SearchGap = 13;
    private readonly MyGuiScreenTerminal screen;
    private readonly ChatState state;
    private readonly MyGuiControlBase[] stock;
    private readonly bool[] stockVisibility;
    private readonly Queue<Action> pending = new();
    private readonly CommsSurface root;
    private readonly Dictionary<(ChatChannel, long), string> drafts = new();
    private CommsSurface directory;
    private MyGuiControlListbox audience;
    private MyGuiControlTable playerTable;
    private CommsSurface conversation;
    private CommsSurface compose;
    private CommsSurface transcript;
    private CommsSurface searchPane;
    private CommsSurface searchRows;
    private MyGuiControlSearchBox playerQuery;
    private MyGuiControlSearchBox messageQuery;
    private CommsDraft composer;
    private MyGuiControlLabel messageHint;
    private MyGuiControlLabel conversationDetail;
    private MyGuiControlLabel rosterCount;
    private MyGuiControlButton sendButton;
    private MyGuiControlScrollablePanel historyScroll;
    private MyGuiControlTextbox authorQuery;
    private MyGuiControlLabel settingsStatus;
    private List<ChatPlayer> roster = new();
    private ChatChannel channel = ChatChannel.Global;
    private long target;
    private bool active;
    private bool settings;
    private bool search;

    private enum RosterSort
    {
        Nearest,
        Name,
        LastMessage,
        LastAccessed,
    }

    private RosterSort rosterSort;
    private bool onlineOnly;
    private bool sameFaction;
    private bool unreadOnly;
    private bool gpsOnly;
    private bool blocked;
    private bool expanded;
    private bool awaitingKey;
    private bool composerTabHeld;
    private int revision;
    private HashSet<(ChatChannel Channel, long Target)> unreadConversations;
    private DateTime rosterNext;
    private DateTime transcriptDay;
    private ChatEntry focusedMessage;
    private ChatEntry unreadBoundary;
    private bool showUnreadWindow;
    private int visitStart;
    private string lastRoster = "";
    private string draftFeedback;
    private string query = "";
    private string author = "";
    private string players = "";

    internal CommsPage(MyGuiScreenTerminal screen, MyGuiControlTabPage nativePage, ChatState state)
    {
        this.screen = screen;
        this.state = state;
        stock = nativePage.Controls.ToArray();
        stockVisibility = new bool[stock.Length];
        root = new CommsSurface(Width, Bottom + 23)
        {
            Name = "BetterChat",
            Visible = false,
            Position = new Vector2(-0.452f, -0.332f),
            OriginAlign = TopLeft,
        };
        nativePage.Controls.Add(root);
    }

    internal void OnTabChanged(bool isComms)
    {
        if (active == isComms)
            return;
        active = isComms;
        root.Visible = active;
        if (!active)
        {
            for (var i = 0; i < stock.Length; i++)
                stock[i].Visible = stockVisibility[i];
            return;
        }
        for (var i = 0; i < stock.Length; i++)
        {
            stockVisibility[i] = stock[i].Visible;
            stock[i].Visible = false;
        }

        state.Update(forceHistory: true);
        roster = state.Roster().ToList();
        settings = false;
        search = false;
        focusedMessage = null;
        (channel, target) = OpeningConversation();
        EnterConversation();
        BuildConversationPage(true);
        state.Remember(channel, target);
    }

    private void Defer(Action action) => pending.Enqueue(action);

    private void EnterConversation()
    {
        // Keep the visual anchor for this visit after View clears the unread state.
        unreadBoundary = state.View(channel, target);
        showUnreadWindow = unreadBoundary != null;
        visitStart = state.LiveCount;
    }

    internal bool HandleInput()
    {
        if (!active || MyScreenManager.GetScreenWithFocus() != screen)
            return false;

        while (pending.Count != 0)
            pending.Dequeue()();

        var input = MyInput.Static;
        if (composerTabHeld)
        {
            // Consume the hold as well as the initial press so Keen's
            // navigation does not move focus a second time while Tab is down.
            composerTabHeld = input.IsKeyPress(MyKeys.Tab);
            if (composerTabHeld)
                return true;
        }

        if (settings)
        {
            if (awaitingKey)
            {
                CaptureKey(input);
                return true;
            }

            if (input.IsNewKeyPressed(MyKeys.Escape))
            {
                LeaveSettings();
                return true;
            }
            return false;
        }

        RefreshIfChanged();
        if (composer.RecallSent())
            return true;
        var ctrl = input.IsAnyCtrlKeyPressed();
        if (ctrl && input.IsNewKeyPressed(MyKeys.F))
        {
            if (!search)
                ToggleSearch();
            screen.FocusedControl = messageQuery.TextBox;
            return true;
        }

        if (!ctrl && !input.IsAnyAltKeyPressed() && input.IsNewKeyPressed(MyKeys.Tab))
        {
            var reverse = input.IsAnyShiftKeyPressed();
            if (!reverse && composer.HasFocus && !composer.IsImeActive && sendButton.Enabled)
            {
                screen.FocusedControl = sendButton;
                composerTabHeld = true;
                return true;
            }
            if (reverse && sendButton.HasFocus)
            {
                screen.FocusedControl = composer;
                composerTabHeld = true;
                return true;
            }
        }

        if (
            composer.HasFocus
            && !composer.IsImeActive
            && EnterKey.Pressed(input)
            && !input.IsAnyAltKeyPressed()
        )
        {
            var shift = input.IsAnyShiftKeyPressed();
            if (!shift && ctrl == state.Options.CtrlEnter)
                Send();
            else if (!ctrl)
                composer.KeypressEnter(false);
            return true;
        }

        // Where plain Enter sends, a late or repeated Enter character is no line break.
        if (
            composer.HasFocus
            && !composer.IsImeActive
            && !ctrl
            && !state.Options.CtrlEnter
            && !input.IsAnyShiftKeyPressed()
            && EnterKey.Repeated(input)
        )
            return true;

        return false;
    }

    private (ChatChannel, long) OpeningConversation()
    {
        var faction = state.Faction?.FactionId ?? 0;
        switch (state.Options.Opening)
        {
            case OpeningView.Global:
                return (ChatChannel.Global, 0);
            case OpeningView.Faction:
                return faction != 0 ? (ChatChannel.Faction, faction) : (ChatChannel.Global, 0);
            case OpeningView.RememberLast:
                var prior = state.GetRemembered();
                if (
                    prior != null
                    && (
                        prior.Channel == ChatChannel.Global
                        || prior.Channel == ChatChannel.Faction
                            && prior.Target == faction
                            && faction != 0
                        || prior.Channel == ChatChannel.Private
                            && roster.Any(player => player.Id == prior.Target)
                    )
                )
                    return (prior.Channel, prior.Target);
                break;
        }

        var recent = state.Recents().FirstOrDefault();
        return recent.Message == null ? (ChatChannel.Global, 0) : recent.Key;
    }

    private string FactionName =>
        state.Faction == null ? "No faction" : $"[{state.Faction.Tag}] {state.Faction.Name}";
    private ChatPlayer Recipient => roster.Find(player => player.Id == target);
    private string Title =>
        channel switch
        {
            ChatChannel.Faction => "Faction",
            ChatChannel.Private => Recipient?.Name ?? state.PlayerName(target),
            _ => "Global",
        };
    private string Audience =>
        channel == ChatChannel.Faction ? $"Faction · {FactionName}"
        : channel == ChatChannel.Private ? $"{Title} · Private"
        : "Global";

    private const float NormalComposerTop = 528;
    private const float WarningComposerTop = 508;

    private string Detail =>
        channel switch
        {
            ChatChannel.Faction => FactionName,
            ChatChannel.Private => "Private · "
                + (
                    Recipient?.Faction == null
                        ? ""
                        : $"[{Recipient.Faction}] {Recipient.FactionName} · "
                )
                + Distance(Recipient),
            _ => "All players on " + state.ServerName,
        };

    private void BuildConversationPage(bool focus)
    {
        root.Controls.Clear();
        root.Divide(Divider, 0, Bottom);
        root.Label(state.ServerName, 0, Bottom + 3, 235, 0.54f);
        if (search)
            root.Label("Ctrl+C  Copy selection", 235, Bottom + 3, 295, 0.54f);
        BuildDirectory();
        BuildConversation();
        if (focus)
            screen.FocusedControl = state.CanSend(channel, target)
                ? (MyGuiControlBase)composer
                : playerQuery.TextBox;
        revision = state.Revision;
    }

    private void BuildDirectory()
    {
        directory = root.Block(0, 0, Rail, Bottom);
        audience = directory.List("BetterChatAudiences", 0, 0, Rail, 2);
        unreadConversations = state.UnreadConversations();
        BuildAudienceRows();
        audience.ItemsSelected += list =>
        {
            if (list.GetLastSelected()?.UserData is ChatChannel selected)
                Defer(() =>
                {
                    if (selected == ChatChannel.Global || state.Faction != null)
                        Select(
                            selected,
                            selected == ChatChannel.Faction ? state.Faction.FactionId : 0
                        );
                    else
                    {
                        list.ClearSelected();
                        if (channel == ChatChannel.Global)
                            list.SelectedItems.Add(list.Items[0]);
                    }
                });
        };

        directory.Heading("Full player list", 0, 76, Rail);
        rosterCount = directory.Label("", Rail - 77, 82, 66, 0.58f);
        rosterCount.Name = "BetterChatRosterCount";
        playerQuery = directory.Search(
            players,
            0,
            114,
            Rail,
            34,
            "BetterChatPlayerSearch",
            "Search players",
            value =>
            {
                players = value;
                BuildRosterRows();
            }
        );
        playerQuery.TextBox.SetToolTip("Search players by name or faction tag");
        directory.Combo(
            "BetterChatRosterSort",
            0,
            155,
            Rail,
            (long)rosterSort,
            key =>
            {
                rosterSort = (RosterSort)key;
                BuildRosterRows();
            },
            "Nearest first",
            "A–Z",
            "Last message",
            "Last accessed"
        );
        directory.Label("Online", 47, 208, 67);
        directory
            .Check(
                "Online only",
                0,
                198,
                onlineOnly,
                enabled =>
                {
                    onlineOnly = enabled;
                    BuildRosterRows();
                }
            )
            .SetToolTip("Show online players only");
        directory.Label("Faction", 161, 208, 67);
        var faction = directory.Check(
            "Same faction",
            114,
            198,
            sameFaction,
            enabled =>
            {
                sameFaction = enabled;
                BuildRosterRows();
            }
        );
        faction.Enabled = state.Faction != null;
        faction.SetToolTip("Show members of your faction only");
        directory.Label("Unread", 275, 208, 67);
        directory
            .Check(
                "Unread",
                228,
                198,
                unreadOnly,
                enabled =>
                {
                    unreadOnly = enabled;
                    BuildRosterRows();
                }
            )
            .SetToolTip("Show private conversations with unread messages");

        playerTable = directory.Put(
            new MyGuiControlTable
            {
                Name = "BetterChatPlayers",
                ColumnsCount = 3,
                VisibleRowsCount = 10,
                Size = Units(Rail, 355),
            },
            0,
            247
        );
        playerTable.SetCustomColumnWidths(new[] { 0.41f, 0.29f, 0.30f });
        playerTable.SetColumnName(0, new StringBuilder("Player"));
        playerTable.SetColumnName(1, new StringBuilder("Faction"));
        playerTable.SetColumnName(2, new StringBuilder("Distance"));
        playerTable.ItemSelected += (table, args) =>
        {
            // A click below the last row selects a row index past the end
            if (args.RowIndex >= table.RowsCount)
                return;
            if (table.GetRow(args.RowIndex)?.UserData is long peer)
                Defer(() => Select(ChatChannel.Private, peer));
        };
        BuildRosterRows();
    }

    private bool ShowUnread(ChatChannel channel, long target) =>
        state.Options.ShowUnreadDots && unreadConversations.Contains((channel, target));

    private void BuildAudienceRows()
    {
        audience.ClearSelected();
        audience.Items.Clear();
        var globalUnread = ShowUnread(ChatChannel.Global, 0);
        var factionUnread = ShowUnread(ChatChannel.Faction, state.Faction?.FactionId ?? 0);
        audience.Items.Add(
            new MyGuiControlListbox.Item(
                new StringBuilder("Global             All players"),
                toolTip: globalUnread ? "Unread messages" : null,
                icon: globalUnread ? ChatArt.UnreadDot() : null,
                userData: ChatChannel.Global
            )
        );
        audience.Items.Add(
            new MyGuiControlListbox.Item(
                new StringBuilder("Faction           " + FactionName),
                toolTip: factionUnread ? "Unread messages"
                    : state.Faction == null ? "Join a faction to use Faction chat."
                    : null,
                icon: factionUnread ? ChatArt.UnreadDot() : null,
                userData: ChatChannel.Faction
            )
        );
        if (channel != ChatChannel.Private)
            audience.SelectedItems.Add(audience.Items[channel == ChatChannel.Faction ? 1 : 0]);
    }

    private void BuildRosterRows()
    {
        var localFaction = state.Faction?.FactionId ?? 0;
        var filtered = roster.Where(player =>
            (!onlineOnly || player.Status == Presence.Online)
            && (!sameFaction || localFaction != 0 && player.FactionId == localFaction)
            && (!unreadOnly || unreadConversations.Contains((ChatChannel.Private, player.Id)))
            && QueryMatches(players, player.Name, player.Faction)
        );
        var lastMessages =
            rosterSort == RosterSort.LastMessage ? state.PrivateLastMessages() : null;
        var ordered = rosterSort switch
        {
            RosterSort.Nearest => filtered
                .OrderBy(player => player.Status == Presence.Offline)
                .ThenBy(player => player.Distance ?? double.PositiveInfinity),
            RosterSort.LastMessage => filtered.OrderByDescending(player =>
                lastMessages.TryGetValue(player.Id, out var timestamp)
                    ? timestamp
                    : DateTime.MinValue
            ),
            RosterSort.LastAccessed => filtered.OrderByDescending(player =>
                state.PrivateLastAccessed(player.Id)
            ),
            _ => filtered.OrderBy(player => player.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        var rows = ordered
            .ThenBy(player => player.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(player => player.Id)
            .ToList();
        rosterCount.Text =
            rows.Count == roster.Count
                ? $"{roster.Count} players"
                : $"{rows.Count} of {roster.Count}";

        var scroll = playerTable.ScrollBar?.Value ?? 0;
        playerTable.Clear();
        foreach (var player in rows)
        {
            var showUnread = ShowUnread(ChatChannel.Private, player.Id);
            var tooltip = $"{player.Name} · {player.Status} · {Distance(player)}";
            var row = new MyGuiControlTable.Row(
                player.Id,
                showUnread ? tooltip + " · Unread messages" : tooltip
            );
            row.AddCell(
                new MyGuiControlTable.Cell(
                    player.Name,
                    icon: ChatArt.UnreadTableIcon(showUnread),
                    iconOriginAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER
                )
            );
            row.AddCell(
                new MyGuiControlTable.Cell(player.Faction == null ? "-" : $"[{player.Faction}]")
            );
            row.AddCell(new MyGuiControlTable.Cell(Distance(player)));
            playerTable.Add(row);
        }
        var selected =
            channel == ChatChannel.Private ? rows.FindIndex(player => player.Id == target) : -1;
        playerTable.SelectedRowIndex = selected >= 0 ? selected : (int?)null;
        if (playerTable.ScrollBar != null)
            playerTable.ScrollBar.Value = Math.Min(
                scroll,
                Math.Max(0, rows.Count - playerTable.VisibleRowsCount)
            );
    }

    private void BuildConversation()
    {
        conversation = root.Block(RightStart, 0, Right, Bottom);
        conversation.Heading(Title, 0, 0, Right);
        conversationDetail = conversation.Label(Detail, 0, 43, Right - 320, 0.66f);
        conversation.Button(
            "Find messages",
            Right - 310,
            37,
            174,
            37,
            () => Defer(ToggleSearch),
            search,
            0.67f
        );
        conversation.Button(
            "Comms settings",
            Right - 128,
            37,
            128,
            37,
            () => Defer(OpenSettings),
            scale: 0.67f
        );
        blocked = state.GpsRule(channel, CurrentDraft, chatCommands: true).Rule == GpsSharing.Deny;
        expanded = blocked || CurrentDraft.Length > ChatState.TextLimit || draftFeedback != null;
        var top = expanded ? WarningComposerTop : NormalComposerTop;
        compose = conversation.Block(0, top, Right, Bottom - top);
        sendButton = new MyGuiControlButton(
            visualStyle: MyGuiControlButtonStyleEnum.SquareSmall,
            toolTip: "Send",
            onButtonClick: _ => Send(),
            highlightType: MyGuiControlHighlightType.WHEN_CURSOR_OVER_OR_FOCUS,
            activateOnMouseRelease: true
        )
        {
            Name = "Send",
            Icon = ChatArt.SendIcon(),
        };
        var sendWidth = sendButton.Size.X / X;
        const float draftGap = 8;
        compose.Label("Send to " + Audience, 0, 14, Right - sendWidth - draftGap);
        composer = new CommsDraft(
            Units(Right - sendWidth - draftGap, 35),
            CurrentDraft,
            state.SentInputs
        );
        compose.Put(composer, 0, 38);
        composer.TextChanged += box =>
        {
            var text = box.Text.ToString();
            drafts[(channel, target)] = text;
            draftFeedback = null;
            UpdateComposer();
        };
        var sendTop = 38 + (composer.Size.Y - sendButton.Size.Y) / (2 * Y);
        compose.Put(sendButton, Right - sendWidth, sendTop);
        messageHint = compose.Label("", 0, 79, Right, 0.61f);
        messageHint.Name = "BetterChatDraftFeedback";

        var historyWidth = search ? Right - SearchWidth - SearchGap : Right;
        transcript = conversation.Block(
            0,
            HistoryTop,
            historyWidth,
            top - HistoryTop,
            MyGuiConstants.TEXTURE_SCROLLABLE_LIST
        );
        transcript.Name = "BetterChatTranscript";
        if (search)
            BuildSearch();
        BuildTranscript(false);
        UpdateComposer();
    }

    private string CurrentDraft =>
        drafts.TryGetValue((channel, target), out var draft) ? draft : "";

    private void UpdateComposer()
    {
        var text = CurrentDraft;
        var gps = state.GpsRule(channel, text, chatCommands: true);
        blocked = gps.Rule == GpsSharing.Deny;
        messageHint.Text = blocked
            ? ChatState.GpsWarning(gps.Channel)
            : draftFeedback
                ?? (
                    text.Length > ChatState.TextLimit
                        ? "Messages can contain up to 200 characters."
                        : ""
                );
        var showWarning = messageHint.Text.Length != 0;
        if (expanded != showWarning)
        {
            expanded = showWarning;
            var top = expanded ? WarningComposerTop : NormalComposerTop;
            compose.Position = Units(0, top) - conversation.Size / 2f;
            compose.SetHeight(Bottom - top);
            transcript.SetHeight(top - HistoryTop);
            if (search)
            {
                searchPane.SetHeight(top - HistoryTop);
                searchRows.SetHeight(top - 250);
            }
            Defer(() => BuildTranscript(true));
        }
        composer.ColorMask = showWarning && text.Length != 0 ? Color.Red.ToVector4() : Vector4.One;
        sendButton.Enabled =
            !blocked && text.Length <= ChatState.TextLimit && state.CanSend(channel, target);
        messageHint.Visible = showWarning;
    }

    private void Send(bool confirmed = false)
    {
        var gps = state.GpsRule(channel, CurrentDraft, chatCommands: true);
        if (composer.TextIsOffensive)
            draftFeedback = "The game rejected this text.";
        else if (!confirmed && gps.Rule == GpsSharing.Confirm && sendButton.Enabled)
        {
            ChatState.ConfirmGps(CurrentDraft, gps.Channel, () => Send(true));
            return;
        }
        else
        {
            var text = CurrentDraft;
            if (state.Send(channel, target, text, out var feedback))
            {
                state.SentInputs.Push(text);
                composer.Text = new StringBuilder();
                drafts.Remove((channel, target));
            }
            // Clearing the composer raises TextChanged, which dismisses old feedback.
            draftFeedback = feedback;
        }
        screen.FocusedControl = composer;
        UpdateComposer();
    }

    internal void Select(ChatChannel next, long recipient)
    {
        if (channel == next && target == recipient)
        {
            screen.FocusedControl = composer;
            return;
        }

        channel = next;
        target = recipient;
        EnterConversation();
        state.Remember(channel, target);
        focusedMessage = null;
        draftFeedback = null;
        author = "";
        BuildConversationPage(true);
    }

    internal void SelectStockWhisper(long recipient)
    {
        var players = stock
            .OfType<MyGuiControlListbox>()
            .FirstOrDefault(control => control.Name == "PlayerListbox");
        var item = players?.Items.FirstOrDefault(candidate =>
            candidate.UserData is MyIdentity identity && identity.IdentityId == recipient
        );
        if (item != null)
        {
            players.SelectSingleItem(item);
            players.ScrollToFirstSelection();
        }
    }

    private void ToggleSearch()
    {
        search = !search;
        BuildConversationPage(!search);
        if (search)
            screen.FocusedControl = messageQuery.TextBox;
    }

    private void RefreshIfChanged()
    {
        if (DateTime.UtcNow >= rosterNext)
        {
            rosterNext = DateTime.UtcNow.AddSeconds(1);
            var fresh = state.Roster().ToList();
            var fingerprint = string.Join(
                "|",
                fresh.Select(player =>
                    $"{player.Id}:{player.Name}:{player.Faction}:{player.Status}:{Distance(player)}"
                )
            );
            if (fingerprint != lastRoster)
            {
                lastRoster = fingerprint;
                roster = fresh;
                BuildRosterRows();
                conversationDetail.Text = Detail;
                UpdateComposer();
            }
        }

        if (state.Revision != revision || transcriptDay != DateTime.Today)
        {
            if (screen.FocusedControl is SelectableMessage selected && selected.IsSelecting)
                return;

            state.MarkRead(channel, target);
            revision = state.Revision;
            var showGlobalUnread = ShowUnread(ChatChannel.Global, 0);
            var ownFaction = state.Faction?.FactionId ?? 0;
            var showFactionUnread = ShowUnread(ChatChannel.Faction, ownFaction);
            unreadConversations = state.UnreadConversations();
            if (
                showGlobalUnread != ShowUnread(ChatChannel.Global, 0)
                || showFactionUnread != ShowUnread(ChatChannel.Faction, ownFaction)
            )
                BuildAudienceRows();
            BuildRosterRows();
            BuildTranscript(true);
        }
    }

    private static bool QueryMatches(string filter, params string[] fields) =>
        filter
            .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .All(token =>
                fields.Any(field =>
                    field?.IndexOf(token, StringComparison.CurrentCultureIgnoreCase) >= 0
                )
            );

    private static string Distance(ChatPlayer player)
    {
        if (player?.Status == Presence.Offline)
            return "Offline";
        if (player?.Status != Presence.Online || !player.Distance.HasValue)
            return "Unknown";
        return player.Distance.Value < 1000
            ? player.Distance.Value.ToString("0", CultureInfo.CurrentCulture) + " m"
            : (player.Distance.Value / 1000.0).ToString("0.#", CultureInfo.CurrentCulture) + " km";
    }
}

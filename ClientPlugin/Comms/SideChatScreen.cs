using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BetterTerminal.Nearby;
using Sandbox.Game.Gui;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Input;
using VRageMath;
using static ClientPlugin.Comms.CommsSurface;

namespace ClientPlugin.Comms;

internal sealed class SideChatScreen : MyGuiScreenBase
{
    private const float Width = 432;
    private const float Height = 338;
    private const float Margin = 10;
    private const float ContentWidth = Width - 2 * Margin;
    private const float HistoryHeight = 164;
    private const float HistoryWidth = ContentWidth - 18;
    private const int RecentLimit = 24;
    private static readonly SideChatAudience[] Audiences = (SideChatAudience[])
        Enum.GetValues(typeof(SideChatAudience));

    private readonly ChatState state;
    private readonly SideChatSession session;
    private readonly NearbyChat nearby;
    private readonly CommsSurface panel;
    private readonly CommsSurface channels;
    private readonly CommsSurface direct;
    private readonly CommsSurface history;
    private readonly MyGuiControlLabel recipient;
    private readonly MyGuiControlLabel feedback;
    private readonly MyGuiControlButton send;
    private readonly CommsDraft draft;
    private MyGuiControlCombobox inbox;
    private MyGuiControlScrollablePanel scroll;
    private ChatEntry[] shown = Array.Empty<ChatEntry>();
    private HashSet<long> unread = new();
    private int stateRevision = -1;
    private int directRevision = -1;
    private bool rebuildHistory = true;
    private bool changingDraft;
    private Action pending;
    private string sendError;

    private (SideChatAudience Audience, long Target) Selection => session.Selection;

    internal SideChatScreen(ChatState state, NearbyChat nearby)
        : base(GetPanelPosition(), null, Units(Width, Height))
    {
        this.state = state;
        this.nearby = nearby;
        session = state.SideChat;
        EnabledBackgroundFade = false;
        CanHideOthers = false;
        DrawMouseCursor = true;
        m_closeOnEsc = true;
        panel = new CommsSurface(Width, Height, MyGuiConstants.TEXTURE_RECTANGLE_DARK_BORDER)
        {
            Name = "BetterSideChat",
        };
        Controls.Add(panel);

        channels = panel.Block(Margin, 8, ContentWidth, 35);
        var close = panel.Button("×", Width - 39, 8, 29, 33, () => pending = () => CloseScreen());
        close.Name = "BetterSideChatClose";
        close.SetToolTip("Close Side Chat");
        direct = panel.Block(Margin, 46, ContentWidth, 35);
        history = panel.Block(
            Margin,
            85,
            ContentWidth,
            HistoryHeight,
            MyGuiConstants.TEXTURE_SCROLLABLE_LIST
        );
        history.Name = "BetterSideChatTranscript";

        recipient = panel.Label("", Margin, 255, ContentWidth, 0.65f, "White");
        recipient.Name = "BetterSideChatRecipient";
        const float draftWidth = ContentWidth - 70;
        draft = panel.Put(
            new CommsDraft(Units(draftWidth, 51), session.Draft(Selection)),
            Margin,
            279
        );
        draft.Name = "BetterSideChatDraft";
        draft.TextChanged += box =>
        {
            if (changingDraft)
                return;
            session.SaveDraft(Selection, box.Text.ToString());
            sendError = null;
            UpdateComposer();
        };
        send = panel.Button("Send", Margin + draftWidth + 7, 287, 63, 34, () => Submit());
        send.Name = "BetterSideChatSend";
        feedback = panel.Label("", Margin, 66, ContentWidth, 0.62f);
        feedback.Name = "BetterSideChatFeedback";

        Refresh();
        FocusedControl = draft.Enabled ? draft : null;
    }

    private static Vector2 GetPanelPosition()
    {
        var area = MyGuiManager.GetSafeFullscreenRectangle();
        var left = MyGuiManager
            .GetNormalizedCoordinateFromScreenCoordinate(new Vector2(area.Left, area.Top))
            .X;
        return new Vector2(left + 0.027f + Units(Width, 0).X / 2, 0.52f);
    }

    public override string GetFriendlyName() => "Better Side Chat";

    public override bool Update(bool hasFocus)
    {
        if (!CommsFeature.Enabled || state.SideChat != session)
        {
            CloseScreenNow();
            return false;
        }
        if (!base.Update(hasFocus))
            return false;
        if (hasFocus)
        {
            var action = pending;
            pending = null;
            action?.Invoke();
            Refresh();
        }
        return true;
    }

    public override void HandleInput(bool receivedFocusInThisUpdate)
    {
        var input = MyInput.Static;
        if (
            !receivedFocusInThisUpdate
            && draft.HasFocus
            && !draft.IsImeActive
            && input.IsNewKeyPressed(MyKeys.Enter)
            && !input.IsAnyAltKeyPressed()
            && !input.IsAnyShiftKeyPressed()
            && input.IsAnyCtrlKeyPressed() == state.Options.CtrlEnter
        )
        {
            Submit();
            return;
        }
        base.HandleInput(receivedFocusInThisUpdate);
    }

    private void BuildChannels()
    {
        channels.Controls.Clear();
        const float width = 88;
        foreach (var audience in Audiences)
        {
            var text = audience.ToString();
            if (audience == SideChatAudience.Direct && unread.Count != 0)
                text += $" ({unread.Count})";
            var button = channels.Button(
                text,
                (int)audience * (width + 5),
                0,
                width,
                33,
                () => pending = () => SelectAudience(audience),
                Selection.Audience == audience
            );
            button.Name = "BetterSideChat" + audience;
            if (audience == SideChatAudience.Nearby)
                button.SetToolTip("Nearby requires a compatible server companion");
        }
    }

    private void BuildDirect()
    {
        direct.Controls.Clear();
        inbox = null;
        if (Selection.Audience != SideChatAudience.Direct)
            return;

        const float slotWidth = 120;
        var x = 0f;
        foreach (var peer in session.Slots)
        {
            var name = session.Name(peer);
            var caption = unread.Contains(peer) ? "• " + name : name;
            var tab = direct.Button(
                caption,
                x,
                0,
                slotWidth,
                33,
                () => pending = () => Select(SideChatAudience.Direct, peer),
                Selection.Target == peer
            );
            tab.Name = "BetterSideChatPeer-" + peer;
            tab.SetToolTip(name + " · " + peer);
            var dismiss = direct.Button(
                "×",
                x + slotWidth + 2,
                0,
                25,
                33,
                () => pending = () => Dismiss(peer)
            );
            dismiss.Name = "BetterSideChatDismiss-" + peer;
            dismiss.SetToolTip("Dismiss " + name);
            x += slotWidth + 33;
        }

        var peers = session.Recents.OrderByDescending(unread.Contains).ToArray();
        if (peers.Length == 0)
            return;
        inbox = direct.Put(
            new MyGuiControlCombobox(
                size: Units(ContentWidth - x, 34),
                openAreaItemsCount: Math.Min(5, peers.Length + 1),
                isAutoscaleEnabled: true,
                isAutoEllipsisEnabled: true
            )
            {
                Name = "BetterSideChatInbox",
            },
            x,
            0
        );
        var parked = unread.Count(peer => !session.Slots.Contains(peer));
        inbox.AddItem(0, parked == 0 ? "Inbox" : $"Inbox ({parked})");
        foreach (var peer in peers)
            inbox.AddItem(peer, (unread.Contains(peer) ? "• " : "") + session.Name(peer));
        inbox.SelectItemByKey(0);
        inbox.ItemSelected += () =>
        {
            var peer = inbox.GetSelectedKey();
            if (peer != 0)
                pending = () => Select(SideChatAudience.Direct, peer);
        };
    }

    private void SelectAudience(SideChatAudience audience)
    {
        var target = audience switch
        {
            SideChatAudience.Faction => state.Faction?.FactionId ?? 0,
            SideChatAudience.Direct => Selection.Audience == audience ? Selection.Target
            : session.Slots.Count == 1 ? session.Slots[0]
            : 0,
            _ => 0,
        };
        Select(audience, target);
    }

    private void Select(SideChatAudience audience, long target)
    {
        if (audience == SideChatAudience.Direct && target != 0)
            session.Open(target);

        session.Selection = (audience, target);
        var channel = GameChannel(audience);
        if (channel.HasValue && (audience != SideChatAudience.Direct || target != 0))
            state.View(channel.Value, target);

        changingDraft = true;
        draft.Text = new StringBuilder(session.Draft(Selection));
        changingDraft = false;
        sendError = null;
        rebuildHistory = true;
        directRevision = -1;
        UpdateComposer();
        FocusedControl = draft.Enabled ? draft : null;
    }

    private void Dismiss(long target)
    {
        session.Dismiss(target);
        if (Selection == (SideChatAudience.Direct, target))
            Select(SideChatAudience.Direct, 0);
    }

    private void Refresh()
    {
        if (rebuildHistory || stateRevision != state.Revision || directRevision != session.Revision)
        {
            var (audience, target) = Selection;
            var channel = GameChannel(audience);
            var entries = audience switch
            {
                SideChatAudience.Nearby => state.Nearby,
                SideChatAudience.Direct when target == 0 => Array.Empty<ChatEntry>(),
                _ => state.Conversation(channel.Value, target),
            };
            var latest = entries.Reverse().Take(RecentLimit).Reverse().ToArray();
            if (rebuildHistory || !shown.SequenceEqual(latest))
                BuildHistory(latest, stayAtEnd: rebuildHistory);
            if (channel.HasValue && (audience != SideChatAudience.Direct || target != 0))
                state.MarkRead(channel.Value, target);

            if (inbox?.IsOpen != true)
            {
                var unreadPeers = state
                    .UnreadConversations()
                    .Where(key => key.Channel == ChatChannel.Private)
                    .Select(key => key.Target)
                    .ToHashSet();
                if (
                    rebuildHistory
                    || !unread.SetEquals(unreadPeers)
                    || directRevision != session.Revision
                )
                {
                    unread = unreadPeers;
                    BuildChannels();
                    BuildDirect();
                    directRevision = session.Revision;
                }
                stateRevision = state.Revision;
            }
            rebuildHistory = false;
        }
        UpdateComposer();
    }

    private void BuildHistory(ChatEntry[] messages, bool stayAtEnd)
    {
        var oldY = scroll?.ScrollbarVPosition ?? 0;
        var wasAtEnd =
            scroll == null || scroll.ScrolledControl.Size.Y - scroll.Size.Y - oldY < 0.005f;
        shown = messages;
        var rows = new List<(CommsPage.SelectableMessage Body, string Time)>();
        var lineHeight = CommsPage.SelectableMessage.NativeLineHeight;
        const float authorStart = 44;
        foreach (var entry in messages)
        {
            var name =
                entry.Sender != 0 && entry.Sender == state.OwnIdentity ? "You" : entry.Author;
            var body = new CommsPage.SelectableMessage(
                entry,
                HistoryWidth - authorStart - 5,
                () => { },
                "",
                name + ": ",
                CommsPage.AuthorColor(entry.Author ?? name),
                lineHeight
            );
            rows.Add((body, entry.Timestamp.ToLocalTime().ToString("HH:mm")));
        }
        var content = new CommsSurface(
            HistoryWidth,
            Math.Max(HistoryHeight, 10 + rows.Sum(row => row.Body.Size.Y / Y))
        );
        var y = 5f;
        foreach (var (body, time) in rows)
        {
            content.Put(body, authorStart, y);
            var clock = new InkCenteredLabel(
                time,
                0.57f,
                new Color(154, 182, 197),
                authorStart * X,
                body
            );
            clock.PutAt(content, authorStart / 2, y + body.FirstLineInkCenter / Y);
            y += body.Size.Y / Y;
        }
        if (rows.Count == 0)
            content.Label(EmptyText(), 10, 10, HistoryWidth - 20, 0.63f);

        history.Controls.Clear();
        scroll = history.Scroll(content, 4, 0, ContentWidth - 8, HistoryHeight);
        if (wasAtEnd || stayAtEnd)
            scroll.SetVerticalScrollbarValue(float.MaxValue);
        else
            scroll.SetVerticalScrollbarValue(oldY);
    }

    private string EmptyText() =>
        Selection.Audience switch
        {
            SideChatAudience.Direct when Selection.Target == 0 =>
                "Select a whisper in the Direct inbox.",
            SideChatAudience.Nearby => "Nearby messages appear here.",
            _ => "No recent messages.",
        };

    private static ChatChannel? GameChannel(SideChatAudience audience) =>
        audience switch
        {
            SideChatAudience.Faction => ChatChannel.Faction,
            SideChatAudience.Global => ChatChannel.Global,
            SideChatAudience.Direct => ChatChannel.Private,
            _ => null,
        };

    private string Unavailable()
    {
        var (audience, target) = Selection;
        return audience switch
        {
            SideChatAudience.Direct when target == 0 => "Direct replies go to the selected player.",
            SideChatAudience.Direct when !state.CanSend(ChatChannel.Private, target) =>
                "This player is unavailable.",
            SideChatAudience.Faction when !state.CanSend(ChatChannel.Faction, target) =>
                "Join a faction to use faction chat.",
            SideChatAudience.Nearby when !nearby.Available =>
                "Nearby requires a compatible server companion.",
            _ when !state.CanSend(ChatChannel.Global, 0) => "Text chat is unavailable.",
            _ => null,
        };
    }

    private void UpdateComposer()
    {
        var (audience, target) = Selection;
        var label = audience switch
        {
            SideChatAudience.Direct when target != 0 => "Whisper to " + session.Name(target),
            SideChatAudience.Direct => "Direct whispers",
            SideChatAudience.Faction
                when state.Faction is { } faction && faction.FactionId == target =>
                "Send to Faction · [" + faction.Tag + "] " + faction.Name,
            SideChatAudience.Nearby => $"Send to Nearby · {NearbyPacket.RadiusMetres / 1000} km",
            _ => "Send to " + audience,
        };
        var text = session.Draft(Selection);
        var unavailable = Unavailable();
        var channel = GameChannel(audience);
        var blocked =
            channel.HasValue && state.GpsRule(channel.Value, text).Rule == GpsSharing.Deny;
        var status =
            unavailable
            ?? sendError
            ?? (blocked ? ChatState.GpsWarning(channel.Value) : null)
            ?? (
                text.Length > ChatState.TextLimit
                    ? "Messages can contain up to 200 characters."
                    : null
            );
        if (feedback.Text != (status ?? ""))
            feedback.Text = status ?? "";
        // Direct tabs occupy the status row. In that case show the status on
        // the address line so a disabled recipient is still clear.
        feedback.Visible = status != null && audience != SideChatAudience.Direct;
        var address =
            audience == SideChatAudience.Direct && status != null ? label + " · " + status : label;
        if (recipient.Text != address)
        {
            recipient.Text = address;
            recipient.SetToolTip(address);
        }
        draft.Enabled = unavailable == null;
        send.Enabled =
            unavailable == null
            && !blocked
            && !string.IsNullOrWhiteSpace(text)
            && text.Length <= ChatState.TextLimit;
    }

    private void Submit()
    {
        if (!send.Enabled || !CommsFeature.Enabled)
            return;
        var key = Selection;
        var text = session.Draft(key);
        var channel = GameChannel(key.Audience);
        if (draft.TextIsOffensive)
        {
            sendError = "The game rejected this text.";
            UpdateComposer();
            return;
        }

        if (channel.HasValue && state.GpsRule(channel.Value, text).Rule == GpsSharing.Confirm)
            ChatState.ConfirmGps(text, channel.Value, () => Send(key, text));
        else
            Send(key, text);
    }

    private void Send((SideChatAudience Audience, long Target) key, string text)
    {
        if (!CommsFeature.Enabled || state.SideChat != session || key != Selection)
            return;
        var channel = GameChannel(key.Audience);
        var sent = channel.HasValue
            ? state.Send(channel.Value, key.Target, text, out sendError, chatCommands: false)
            : nearby.Send(text, out sendError);
        if (sent && session.Draft(key) == text)
        {
            session.SaveDraft(key, "");
            changingDraft = true;
            draft.Text = new StringBuilder();
            changingDraft = false;
        }
        FocusedControl = draft;
        UpdateComposer();
    }
}

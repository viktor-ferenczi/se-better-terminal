using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BetterTerminal.Nearby;
using Sandbox;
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
    private const float Width = 416;
    private const float Height = 264;
    private const float Margin = 8;
    private const float ContentWidth = Width - 2 * Margin;
    private const float HistoryTop = 44;
    private const float HistoryHeight = 128;
    private const float HistoryWidth = ContentWidth - 14;
    private const float ButtonSize = 32;
    private const float ButtonStep = 36;
    private const float AvatarSize = 27;
    private const int QuickSlots = 2;
    private const int RecentLimit = 24;

    private const string Icons = @"Textures\GUI\Icons\";
    private static readonly string[] AudienceIcons =
    {
        Icons + "GroupIcon.dds",
        Icons + @"buttons\Planet.dds",
        Icons + @"HUD 2017\SignalMode.png",
        Icons + "Envelope.dds",
    };
    private static readonly SideChatAudience[] Audiences = (SideChatAudience[])
        Enum.GetValues(typeof(SideChatAudience));

    private readonly ChatState state;
    private readonly SideChatSession session;
    private readonly NearbyChat nearby;
    private readonly CommsSurface panel;
    private readonly CommsSurface direct;
    private readonly CommsSurface history;
    private readonly CommsSurface inbox;
    private readonly MyGuiControlButton[] channelButtons = new MyGuiControlButton[Audiences.Length];
    private readonly MyGuiControlImage inboxUnread;
    private readonly MyGuiControlLabel recipient;
    private readonly MyGuiControlLabel feedback;
    private readonly MyGuiControlButton send;
    private readonly CommsDraft draft;
    private MyGuiControlScrollablePanel scroll;
    private ChatEntry[] shown = Array.Empty<ChatEntry>();
    private long[] waiting = Array.Empty<long>();
    private (long Peer, string Name, string Texture, bool Unread)[] quick = Array.Empty<(
        long,
        string,
        string,
        bool
    )>();
    private int stateRevision = -1;
    private bool rebuildHistory = true;
    private bool inboxOpen;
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
        panel = new CommsSurface(Width, Height) { Name = "BetterSideChat" };
        Controls.Add(panel);

        foreach (var audience in Audiences)
        {
            var index = (int)audience;
            var button = PutButton(
                panel,
                "BetterSideChat" + audience,
                Margin + index * ButtonStep,
                3,
                () => pending = () => SelectAudience(audience)
            );
            button.Icon = ChatArt.NativeIcon(AudienceIcons[index], 27);
            channelButtons[index] = button;
        }
        inboxUnread = AddUnreadDot(panel, Margin + (int)SideChatAudience.Direct * ButtonStep, 3);
        var close = PutButton(
            panel,
            "BetterSideChatClose",
            Width - Margin - ButtonSize,
            3,
            () => pending = () => CloseScreen()
        );
        close.Icon = ChatArt.NativeIcon(MyGuiConstants.TEXTURE_ICON_CLOSE, 23);
        close.SetToolTip("Close Side Chat");
        direct = panel.Block(
            Margin + Audiences.Length * ButtonStep + 7,
            3,
            QuickSlots * ButtonStep,
            ButtonSize
        );

        history = panel.Block(Margin, HistoryTop, ContentWidth, HistoryHeight);
        history.Name = "BetterSideChatTranscript";
        inbox = panel.Block(Margin, HistoryTop, ContentWidth, HistoryHeight);
        inbox.Visible = false;

        recipient = panel.Label("", Margin, 194, ContentWidth, 0.65f, "White");
        recipient.Name = "BetterSideChatRecipient";
        const float draftWidth = ContentWidth - ButtonSize - 6;
        draft = panel.Put(
            new CommsDraft(Units(draftWidth, 48), session.Draft(Selection), HudOpacity),
            Margin,
            214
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
        send = PutButton(panel, "BetterSideChatSend", Margin + draftWidth + 6, 222, Submit);
        send.Icon = ChatArt.SendIcon();
        send.SetToolTip("Send message");
        feedback = panel.Label("", Margin, 174, ContentWidth, 0.62f);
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
        if (inboxOpen && input.IsNewKeyPressed(MyKeys.Escape))
        {
            ToggleInbox();
            FocusedControl = draft.Enabled ? draft : null;
            return;
        }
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

    private static float HudOpacity => MySandboxGame.Config.HUDBkOpacity;

    private sealed class HudButton(Action action)
        : MyGuiControlButton(
            visualStyle: MyGuiControlButtonStyleEnum.SquareSmall,
            size: Units(ButtonSize, ButtonSize),
            onButtonClick: _ => action(),
            activateOnMouseRelease: true
        )
    {
        protected override void DrawBackground(float transitionAlpha) =>
            base.DrawBackground(
                transitionAlpha * HudOpacity * (Checked || HasHighlight || HasFocus ? 0.85f : 0.38f)
            );
    }

    private static MyGuiControlButton PutButton(
        CommsSurface parent,
        string name,
        float x,
        float y,
        Action action
    ) => parent.Put(new HudButton(action) { Name = name }, x, y);

    private static MyGuiControlImage AddUnreadDot(CommsSurface parent, float x, float y) =>
        parent.Put(
            new MyGuiControlImage(size: Units(28, 28), textures: new[] { ChatArt.UnreadDot() })
            {
                IsActiveControl = false,
                Name = "BetterSideChatUnread",
            },
            x + 13,
            y - 10
        );

    private void UpdateChannelButtons()
    {
        foreach (var audience in Audiences)
        {
            var button = channelButtons[(int)audience];
            button.Checked =
                audience == SideChatAudience.Direct ? inboxOpen : Selection.Audience == audience;
            var title = audience switch
            {
                SideChatAudience.Faction => state.Faction is { } faction
                    ? $"Faction · [{faction.Tag}] {faction.Name}"
                    : "Faction · Join a faction to send",
                SideChatAudience.Global => "Global · All players",
                SideChatAudience.Nearby => nearby.Available
                    ? $"Nearby · Within {NearbyPacket.RadiusMetres / 1000} km"
                    : "Nearby · Requires a compatible server companion",
                _ => $"Direct · {waiting.Length} unread",
            };
            if (button.Checked)
                title += audience == SideChatAudience.Direct ? " · Inbox open" : " · Selected";
            if (button.ToolTip != title)
                button.SetToolTip(title);
        }
        inboxUnread.Visible = waiting.Length != 0;
    }

    private void UpdateQuickPeers()
    {
        var active = Selection.Audience == SideChatAudience.Direct ? Selection.Target : 0;
        IEnumerable<long> visible = waiting.Take(QuickSlots);
        if (active != 0)
            visible = waiting.Take(QuickSlots - 1).Prepend(active);
        var pixels = (int)
            Math.Ceiling(MyGuiManager.GetScreenSizeFromNormalizedSize(Units(0, AvatarSize)).Y);
        var next = visible
            .Select(peer =>
                (
                    Peer: peer,
                    Name: session.Name(peer),
                    Texture: state.Avatar(peer, pixels),
                    Unread: peer != active
                )
            )
            .ToArray();
        if (quick.SequenceEqual(next))
            return;
        quick = next;
        direct.Controls.Clear();
        for (var index = 0; index < quick.Length; index++)
        {
            var (peer, name, texture, unread) = quick[index];
            var x = index * ButtonStep;
            var tab = PutButton(
                direct,
                "BetterSideChatPeer-" + peer,
                x,
                0,
                () => pending = () => Select(SideChatAudience.Direct, peer)
            );
            tab.Checked = !unread;
            tab.SetToolTip($"{name} · {(unread ? "Unread whisper" : "Selected recipient")}");
            var username = state.PlayerName(peer);
            var size = Units(AvatarSize, AvatarSize);
            var image = new MyGuiControlImage(
                size: size,
                textures: new[]
                {
                    texture
                        ?? state.InitialsTexture(
                            CommsPage.InitialsBackground(CommsPage.AuthorColor(username))
                        ),
                }
            )
            {
                Name = texture == null ? "BetterSideChatInitialsTile" : "BetterSideChatAvatar",
                IsActiveControl = false,
            };
            tab.Elements.Add(image);
            if (texture == null)
            {
                tab.Elements.Add(
                    new InkCenteredLabel(
                        ChatAvatars.Initials(username),
                        0.58f,
                        ChatArt.InitialsColor,
                        size.X,
                        image
                    )
                    {
                        Name = "BetterSideChatInitials",
                        IsActiveControl = false,
                    }
                );
            }
            if (unread)
                AddUnreadDot(direct, x, 0);
        }
    }

    private void ToggleInbox()
    {
        inboxOpen = !inboxOpen;
        inbox.Visible = inboxOpen;
        history.Visible = !inboxOpen;
        if (inboxOpen)
            BuildInbox();
    }

    private void BuildInbox()
    {
        inbox.Controls.Clear();
        if (waiting.Length == 0)
        {
            inbox.Label("No unread whispers.", 6, 6, ContentWidth - 12);
            return;
        }
        var list = inbox.List(
            "BetterSideChatInbox",
            0,
            0,
            ContentWidth,
            Math.Min(waiting.Length, 4),
            compact: true,
            scroll: waiting.Length > 4
        );
        foreach (var peer in waiting)
            list.Items.Add(
                new MyGuiControlListbox.Item(
                    new StringBuilder(session.Name(peer)),
                    icon: ChatArt.UnreadDot(),
                    userData: peer
                )
            );
        list.ItemsSelected += selected =>
        {
            if (selected.GetLastSelected()?.UserData is long peer)
                pending = () => Select(SideChatAudience.Direct, peer);
        };
    }

    private void SelectAudience(SideChatAudience audience)
    {
        if (audience == SideChatAudience.Direct)
            ToggleInbox();
        else
            Select(
                audience,
                audience == SideChatAudience.Faction ? state.Faction?.FactionId ?? 0 : 0
            );
    }

    private void Select(SideChatAudience audience, long target)
    {
        if (inboxOpen)
            ToggleInbox();
        session.Selection = (audience, target);
        var channel = GameChannel(audience);
        if (channel.HasValue && (audience != SideChatAudience.Direct || target != 0))
            state.View(channel.Value, target);

        changingDraft = true;
        draft.Text = new StringBuilder(session.Draft(Selection));
        changingDraft = false;
        sendError = null;
        rebuildHistory = true;
        UpdateComposer();
        FocusedControl = draft.Enabled ? draft : null;
    }

    private void Refresh()
    {
        if (rebuildHistory || stateRevision != state.Revision)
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

            var unread = state
                .UnreadConversations()
                .Where(key => key.Channel == ChatChannel.Private)
                .Select(key => key.Target)
                .ToHashSet();
            var pendingPeers = session
                .Recents.Where(peer => peer != target || audience != SideChatAudience.Direct)
                .Where(unread.Contains)
                .ToArray();
            if (!waiting.SequenceEqual(pendingPeers))
            {
                waiting = pendingPeers;
                if (inboxOpen)
                    BuildInbox();
            }
            UpdateQuickPeers();
            stateRevision = state.Revision;
            rebuildHistory = false;
        }
        UpdateChannelButtons();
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
                lineHeight,
                showTextShadow: true
            );
            rows.Add((body, entry.Timestamp.ToLocalTime().ToString("HH:mm")));
        }
        var rowsHeight = rows.Sum(row => row.Body.Size.Y / Y);
        var content = new CommsSurface(HistoryWidth, Math.Max(HistoryHeight, 10 + rowsHeight));
        var y = content.Size.Y / Y - rowsHeight - 5;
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
            content.Label(EmptyText(), 10, HistoryHeight - 25, HistoryWidth - 20, 0.63f);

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
        feedback.Visible = status != null;
        if (recipient.Text != label)
        {
            recipient.Text = label;
            recipient.SetToolTip(label);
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

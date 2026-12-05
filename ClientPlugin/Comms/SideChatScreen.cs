using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Sandbox;
using Sandbox.Game.Gui;
using Sandbox.Game.GUI.HudViewers;
using Sandbox.Game.World;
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
    // The transcript covers the stock HUD chat (MyGuiScreenHudSpace's chat control).
    private const float Width = 0.339f / X;
    private const float HistoryHeight = 0.28f / Y;
    private const float Margin = 8;
    private const float ContentWidth = Width - 2 * Margin;

    // Labels start their glyphs this far right of their position: the font's side bearing.
    private const float TextLeft = Margin - 2;
    private const float HistoryWidth = ContentWidth - 14;
    private const float ButtonTop = 3;
    private const float HistoryTop = 44;
    private const float HistoryBottom = HistoryTop + HistoryHeight;

    // The stock chat leaves this strip under its last line. It holds the composer's status line.
    private const float StatusHeight = 17;
    private const float ComposeTop = HistoryBottom + 2;
    private const float ComposeInset = 8;
    private const float ComposeHeight = 0.032f; // MyGuiScreenChat's textbox height.
    private const float Height = ComposeTop + ComposeInset + ComposeHeight / Y;
    private const int BackdropAlpha = 26; // 10% of the 8-bit alpha range.
    private const float ButtonSize = 32;
    private const float ButtonStep = 36;
    private const float AvatarSize = 27;
    private const int PeerRefreshFrames = 30;
    private const int RecentLimit = 24;

    private static readonly Color SelectedColor = new(255, 204, 51);
    private static readonly Color UnreadColor = new(0, 229, 255);
    private const string BlankTexture = @"Textures\GUI\Blank.dds";
    private const float DividerX = Margin + 3 * ButtonStep + 2;
    private const float DirectX = DividerX + 9;
    private const int QuickSlots = (int)((Width - Margin - DirectX) / ButtonStep);
    private static readonly MyGuiControlButton.StyleDefinition SendStyle = new()
    {
        NormalTexture = FitButtonTexture(MyGuiConstants.TEXTURE_BUTTON_SQUARE_SMALL_NORMAL),
        HighlightTexture = FitButtonTexture(MyGuiConstants.TEXTURE_BUTTON_SQUARE_SMALL_HIGHLIGHT),
        FocusTexture = FitButtonTexture(MyGuiConstants.TEXTURE_BUTTON_SQUARE_SMALL_FOCUS),
        ActiveTexture = FitButtonTexture(MyGuiConstants.TEXTURE_BUTTON_SQUARE_SMALL_ACTIVE),
    };
    private static readonly SideChatAudience[] Channels =
    {
        SideChatAudience.Global,
        SideChatAudience.Faction,
        SideChatAudience.Nearby,
    };
    private readonly bool composing;
    private readonly ChatState state;
    private readonly SideChatSession session;
    private readonly CommsSurface panel;
    private readonly CommsSurface direct;
    private readonly CommsSurface history;
    private readonly HudButton[] channelButtons = new HudButton[Channels.Length];
    private readonly List<(ChatEntry Entry, float Top, float Bottom)> rowBounds = new();
    private readonly MyGuiControlLabel recipient;
    private readonly MyGuiControlLabel feedback;
    private readonly MyGuiControlButton send;
    private readonly CommsDraft draft;
    private MyGuiControlScrollablePanel scroll;
    private ChatEntry[] shown = Array.Empty<ChatEntry>();
    private (long Peer, string Name, string Texture, bool Unread, bool Selected)[] quick =
        Array.Empty<(long, string, string, bool, bool)>();
    private int peerRefreshAge;
    private (SideChatAudience Audience, long Target) displayed;
    private int stateRevision = -1;
    private bool changingDraft;
    private bool canSubmit;
    private Action pending;
    private string sendError;
    private float fade = 1f;
    private bool escaped;

    // The open composer, for mods that ask whether the chat input is open.
    private static SideChatScreen composer;

    internal static bool ComposerVisible => composer?.draft.Visible == true;

    private (SideChatAudience Audience, long Target) Selection =>
        composing ? session.Selection : session.PublicSelection;

    internal bool IsCurrentSession => state.SideChat == session;

    internal SideChatScreen(ChatState state, bool composing = true)
        : base(GetPanelPosition(), null, Units(Width, Height))
    {
        this.composing = composing;
        this.state = state;
        session = state.SideChat;
        EnabledBackgroundFade = false;
        CanHideOthers = false;
        DrawMouseCursor = true;
        m_closeOnEsc = true;
        panel = new CommsSurface(Width, Height) { Name = "BetterSideChat" };
        Controls.Add(panel);

        for (var index = 0; index < Channels.Length; index++)
        {
            var audience = Channels[index];
            channelButtons[index] = PutButton(
                panel,
                "BetterSideChat" + audience,
                Margin + index * ButtonStep,
                ButtonTop,
                () => pending = () => SelectChannel(audience)
            );
            channelButtons[index].Icon = ChatArt.NativeIcon(
                audience switch
                {
                    SideChatAudience.Faction => @"Textures\GUI\Icons\HUD 2017\PlayerList.png",
                    SideChatAudience.Global => @"Textures\GUI\Icons\buttons\Planet.dds",
                    SideChatAudience.Nearby => @"Textures\GUI\Icons\HUD 2017\SignalMode.png",
                    _ => throw new ArgumentOutOfRangeException(nameof(audience)),
                },
                27
            );
        }
        panel.Put(
            new MyGuiControlImage(size: Units(2, 22), textures: new[] { BlankTexture })
            {
                Name = "BetterSideChatDivider",
                ColorMask = new Color(155, 159, 161, 153).ToVector4(),
                IsActiveControl = false,
            },
            DividerX,
            ButtonTop + 5
        );
        direct = panel.Block(DirectX, ButtonTop, QuickSlots * ButtonStep, ButtonSize);
        history = panel.Block(0, HistoryTop, Width, HistoryHeight);
        history.Name = "BetterSideChatTranscript";

        if (!composing)
            return;

        recipient = panel.Label(
            "",
            TextLeft,
            HistoryBottom - StatusHeight,
            ContentWidth,
            0.65f,
            "White"
        );
        recipient.Name = "BetterSideChatRecipient";
        // Convert the vertical layout units to the same physical size horizontally.
        var guiPixels = MyGuiManager.GetScreenSizeFromNormalizedSize(Vector2.One);
        var aspect = guiPixels.Y / guiPixels.X;
        var inset = ComposeInset * Y * aspect;
        var gap = inset / 2;
        var sendSize = new Vector2(ComposeHeight * aspect, ComposeHeight);
        var draftWidth = Width * X - 2 * inset - gap - sendSize.X;
        draft = panel.Put(
            new CommsDraft(
                new Vector2(draftWidth, ComposeHeight),
                session.Draft(Selection),
                HudOpacity
            ),
            inset / X,
            ComposeTop
        );
        draft.Name = "BetterSideChatDraft";
        draft.TextChanged += box =>
        {
            if (changingDraft)
                return;
            state.SentInputs.Edited();
            session.SaveDraft(Selection, box.Text.ToString());
            sendError = null;
            UpdateComposer();
        };
        send = panel.Put(
            new HudButton(sendSize, () => pending = Submit, prominent: true)
            {
                Name = "BetterSideChatSend",
                CustomStyle = SendStyle,
                Size = sendSize,
            },
            (inset + draftWidth + gap) / X,
            ComposeTop
        );
        send.Icon = ChatArt.SendIcon();
        send.ShowTooltipWhenDisabled = true;
        var shortcuts = new MyToolTips("Send Message: Enter");
        shortcuts.AddToolTip("New Line: Shift+Enter");
        shortcuts.AddToolTip("Open Comms: Ctrl+Enter");
        shortcuts.AddToolTip("Next Tab: Tab");
        shortcuts.AddToolTip("Previous Tab: Shift+Tab");
        shortcuts.AddToolTip("Previous Channel Tab: Ctrl+PageUp");
        shortcuts.AddToolTip("Next Channel Tab: Ctrl+PageDown");
        send.SetToolTip(shortcuts);
        feedback = panel.Label("", TextLeft, HistoryBottom - StatusHeight, ContentWidth, 0.62f);
        feedback.Name = "BetterSideChatFeedback";

        Refresh();
        FocusedControl = draft.Enabled ? draft : null;
        composer = this;
        // Keeps the stock HUD chat's idle time at zero while the input is open.
        MyHud.Chat.ChatOpened();
    }

    private static Vector2 GetPanelPosition()
    {
        // The bottom left corner of the stock HUD chat, as MyGuiScreenHudSpace.Draw places it.
        var hud = new Vector2(0.014f, 0.81f);
        var corner =
            MyGuiScreenHudBase.ConvertHudToNormalizedGuiPosition(ref hud)
            + new Vector2(0.002f, -0.07f);
        return corner + Units(Width / 2, Height / 2 - HistoryBottom);
    }

    public override string GetFriendlyName() => "Better Side Chat";

    public override bool Update(bool hasFocus)
    {
        if (!CommsFeature.SideChatEnabled || !IsCurrentSession)
        {
            CloseScreenNow();
            return false;
        }
        if (!base.Update(hasFocus))
            return false;
        if (composing && !escaped)
            state.Touch();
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
        var shift = input.IsAnyShiftKeyPressed();
        var control = input.IsAnyCtrlKeyPressed();
        // Escape leaves the chat and hides it; Enter on an empty input leaves
        // it up until it fades, like the stock HUD chat.
        if (input.IsNewKeyPressed(MyKeys.Escape))
            escaped = true;
        if (!receivedFocusInThisUpdate && !draft.IsImeActive && !input.IsAnyAltKeyPressed())
        {
            if (!control && input.IsNewKeyPressed(MyKeys.Tab))
            {
                CycleTabs(shift ? -1 : 1);
                return;
            }
            if (control && !shift)
            {
                var previous = input.IsNewKeyPressed(MyKeys.PageUp);
                if (previous || input.IsNewKeyPressed(MyKeys.PageDown))
                {
                    // Direct conversations use the last selected public tab as the anchor.
                    var index = Array.IndexOf(Channels, session.PublicSelection.Audience);
                    var next = (index + (previous ? -1 : 1) + Channels.Length) % Channels.Length;
                    SelectChannel(Channels[next]);
                    return;
                }
                if (input.IsNewKeyPressed(MyKeys.Enter))
                {
                    if (
                        CommsFeature.OpenTerminalComms(
                            MySession.Static?.LocalCharacter,
                            GameChannel(Selection.Audience),
                            Selection.Target
                        )
                    )
                        CloseScreenNow();
                    return;
                }
            }
            var older = input.IsNewKeyPressed(MyKeys.Up);
            if (
                draft.HasFocus
                && !control
                && !shift
                && (older || input.IsNewKeyPressed(MyKeys.Down))
                && RecallSent(older)
            )
                return;
            if (draft.HasFocus && !control && input.IsNewKeyPressed(MyKeys.Enter))
            {
                if (shift)
                    draft.InsertChar(compositionEnd: true, '\n');
                else if (string.IsNullOrWhiteSpace(session.Draft(Selection)))
                    CloseScreen();
                else
                    Submit();
                return;
            }
        }
        base.HandleInput(receivedFocusInThisUpdate);
    }

    // Up and Down walk the sent messages like in the stock chat. In a message
    // of several lines they move between its lines first.
    private bool RecallSent(bool older)
    {
        var text = draft.Text.ToString();
        var caret = Math.Min(draft.Caret, text.Length);
        if ((older ? text.Substring(0, caret) : text.Substring(caret)).IndexOf('\n') >= 0)
            return false;
        var recalled = older ? state.SentInputs.Older(text) : state.SentInputs.Newer();
        if (recalled == null)
            return false;
        changingDraft = true;
        draft.Text = new StringBuilder(recalled);
        draft.Caret = recalled.Length;
        changingDraft = false;
        session.SaveDraft(Selection, recalled);
        sendError = null;
        UpdateComposer();
        return true;
    }

    private static float HudOpacity => MySandboxGame.Config.HUDBkOpacity;

    // Keen's small button textures are fixed-size corner sprites by default.
    private static MyGuiCompositeTexture FitButtonTexture(MyGuiCompositeTexture texture) =>
        new() { Center = texture.LeftTop };

    private sealed class HudButton(Vector2 size, Action action, bool prominent = false)
        : MyGuiControlButton(
            visualStyle: MyGuiControlButtonStyleEnum.SquareSmall,
            size: size,
            onButtonClick: _ => action(),
            activateOnMouseRelease: true
        )
    {
        internal bool HasUnreadBorder { get; set; }

        protected override void DrawBackground(float transitionAlpha)
        {
            base.DrawBackground(
                transitionAlpha
                    * HudOpacity
                    * (prominent || Checked || HasHighlight || HasFocus ? 0.85f : 0.38f)
            );
            if (!Checked && !HasUnreadBorder)
                return;

            // Match the native button's pixel origin while its internal padding is applied.
            var topLeft = new Vector2I(
                MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(
                    GetPositionAbsoluteTopLeft()
                )
            );
            var pixels = new Vector2I(MyGuiManager.GetScreenSizeFromNormalizedSize(Size));
            int Pixels(float units) =>
                Math.Max(
                    1,
                    (int)
                        MathF.Round(MyGuiManager.GetScreenSizeFromNormalizedSize(Units(0, units)).Y)
                );
            void Fill(int x, int y, int width, int height, Color color) =>
                MyGuiManager.DrawSpriteBatch(
                    BlankTexture,
                    new Rectangle(topLeft.X + x, topLeft.Y + y, width, height),
                    color * transitionAlpha,
                    ignoreBounds: false,
                    waitTillLoaded: true
                );

            // Yellow frames the selected tab, cyan a tab or player with unread messages.
            if (Checked || HasUnreadBorder)
            {
                var color = Checked ? SelectedColor : UnreadColor;
                var line = Pixels(2);
                Fill(0, 0, pixels.X, line, color);
                Fill(0, pixels.Y - line, pixels.X, line, color);
                Fill(0, line, line, pixels.Y - 2 * line, color);
                Fill(pixels.X - line, line, line, pixels.Y - 2 * line, color);
            }
        }
    }

    private static HudButton PutButton(
        CommsSurface parent,
        string name,
        float x,
        float y,
        Action action
    ) => parent.Put(new HudButton(Units(ButtonSize, ButtonSize), action) { Name = name }, x, y);

    public override bool CloseScreen(bool isUnloading = false)
    {
        if (!base.CloseScreen(isUnloading))
            return false;
        if (escaped)
            state.HideTranscript();
        if (composing)
        {
            draft.Visible = false;
            send.Visible = false;
            recipient.Visible = false;
            feedback.Visible = false;
        }
        return true;
    }

    protected override void OnClosed()
    {
        if (composer == this)
        {
            composer = null;
            MyHud.Chat.ChatClosed();
        }
        base.OnClosed();
    }

    private void DrawBackdrop(float alpha)
    {
        var height =
            draft?.Visible == true
                ? (ComposeTop + ComposeInset) * Y + ComposeHeight
                : HistoryBottom * Y;
        MyGuiManager.DrawSpriteBatch(
            BlankTexture,
            GetPositionAbsoluteTopLeft(),
            new Vector2(Width * X, height),
            new Color(16, 26, 32, (int)MathF.Round(BackdropAlpha * alpha)),
            TopLeft
        );
    }

    internal void DrawPassive()
    {
        m_position = GetPanelPosition();
        Refresh();
        // Outside compose mode the strip shows only while a whisper or another tab is unread.
        // Draw the transcript alone otherwise: a visibility change on the
        // strip would not reach a panel that is drawn without being updated.
        // Like the stock HUD chat, the closed panel has no backdrop, and
        // the transcript fades out a while after the last message.
        fade = state.TranscriptHidden
            ? 0f
            : HudFade.Next(fade, state.IdleMilliseconds, MyHudControlChat.FADE_OUT_TIME);
        var strip =
            quick.Any(slot => slot.Unread) || channelButtons.Any(tab => tab.HasUnreadBorder);
        if (strip)
            foreach (var control in panel.Controls.GetVisibleControls())
                if (control != history)
                    control.Draw(1f, 1f);
        if (fade > 0f)
            history.Draw(fade, fade);
    }

    public override bool Draw()
    {
        DrawBackdrop(m_transitionAlpha);
        var drawn = base.Draw();
        if (
            drawn
            && m_transitionAlpha >= 1f
            && MyScreenManager.GetScreenWithFocus() == this
            && scroll != null
        )
        {
            // Only acknowledge complete transcript rows inside this viewport.
            // Scrolling and passive HUD frames can leave a whisper unread.
            var top = scroll.ScrollbarVPosition;
            state.MarkVisibleRead(rowBounds, top - 0.001f, top + scroll.Size.Y + 0.001f);
        }
        return drawn;
    }

    private void UpdateChannelButtons()
    {
        for (var index = 0; index < Channels.Length; index++)
        {
            var audience = Channels[index];
            var button = channelButtons[index];
            button.Checked = Selection.Audience == audience;
            var title = audience switch
            {
                SideChatAudience.Faction => state.Faction is { } faction
                    ? $"Faction · [{faction.Tag}] {faction.Name}"
                    : "Faction · Join a faction to send",
                SideChatAudience.Global => "Global · All players",
                SideChatAudience.Nearby => state.NearbyAvailable
                    ? "Nearby · Whisper to players within 200 m or in radio contact"
                    : "Nearby · Needs multiplayer and a known local position",
                _ => audience.ToString(),
            };
            if (button.Checked)
                title += " · Selected";
            if (button.ToolTip != title)
                button.SetToolTip(title);
        }
    }

    private void UpdateUnread()
    {
        var unread = state.UnreadConversations();
        // The selected tab shows its own messages, so only the others are marked.
        for (var index = 0; index < Channels.Length; index++)
            channelButtons[index].HasUnreadBorder =
                Channels[index] != Selection.Audience
                && Channels[index] switch
                {
                    SideChatAudience.Global => unread.Contains((ChatChannel.Global, 0)),
                    SideChatAudience.Faction => unread.Contains(
                        (ChatChannel.Faction, state.Faction?.FactionId ?? 0)
                    ),
                    _ => state.HasUnreadNearby,
                };
        UpdateQuickPeers(
            unread
                .Where(key => key.Channel == ChatChannel.Private)
                .Select(key => key.Target)
                .ToHashSet()
        );
    }

    private void UpdateQuickPeers(HashSet<long> unread)
    {
        peerRefreshAge = 0;
        var pixels = (int)
            Math.Ceiling(MyGuiManager.GetScreenSizeFromNormalizedSize(Units(0, AvatarSize)).Y);
        // Senders of unread whispers and everyone a Nearby message would reach.
        // With more players than slots, the unread ones keep theirs.
        var present = session
            .Recents.Where(unread.Contains)
            .Concat(state.NearbyPlayers())
            .ToHashSet();
        var strip = session.Strip(present);
        var spare = QuickSlots - Math.Min(QuickSlots, strip.Count(unread.Contains));
        var next = strip
            .Where(peer => unread.Contains(peer) || spare-- > 0)
            .Take(QuickSlots)
            .Select(peer =>
                (
                    Peer: peer,
                    Name: state.PlayerName(peer),
                    Texture: state.Avatar(peer, pixels),
                    Unread: unread.Contains(peer),
                    Selected: Selection == (SideChatAudience.Direct, peer)
                )
            )
            .ToArray();
        if (quick.SequenceEqual(next))
            return;
        quick = next;
        direct.Controls.Clear();
        for (var index = 0; index < quick.Length; index++)
        {
            var (peer, name, texture, isUnread, selected) = quick[index];
            var x = index * ButtonStep;
            var tab = PutButton(
                direct,
                "BetterSideChatPeer-" + peer,
                x,
                0,
                () => pending = () => SelectPeer(peer, name)
            );
            tab.Checked = selected;
            tab.HasUnreadBorder = isUnread;
            tab.SetToolTip(name + (isUnread ? " · Unread whisper" : " · Whisper"));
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
        }
    }

    // Tab walks the whole strip: the channels, then the listed players.
    private void CycleTabs(int step)
    {
        var peer =
            Selection.Audience == SideChatAudience.Direct
                ? Array.FindIndex(quick, slot => slot.Peer == Selection.Target)
                : -1;
        var index =
            peer >= 0
                ? Channels.Length + peer
                : Array.IndexOf(Channels, session.PublicSelection.Audience);
        var count = Channels.Length + quick.Length;
        var next = (index + step + count) % count;
        if (next < Channels.Length)
            SelectChannel(Channels[next]);
        else
            SelectPeer(quick[next - Channels.Length].Peer, quick[next - Channels.Length].Name);
    }

    private void SelectPeer(long peer, string name)
    {
        session.SelectDirect(peer, name);
        Select(SideChatAudience.Direct, peer);
    }

    private void SelectChannel(SideChatAudience audience) =>
        Select(audience, audience == SideChatAudience.Faction ? state.Faction?.FactionId ?? 0 : 0);

    private void Select(SideChatAudience audience, long target)
    {
        session.Select(audience, target);
        var channel = GameChannel(audience);
        if (channel.HasValue)
            state.Visit(channel.Value, target);

        changingDraft = true;
        draft.Text = new StringBuilder(session.Draft(Selection));
        changingDraft = false;
        sendError = null;
        UpdateComposer();
        FocusedControl = draft.Enabled ? draft : null;
    }

    private void Refresh()
    {
        var selection = Selection;
        var changedAudience = displayed != selection;
        if (changedAudience || stateRevision != state.Revision)
        {
            var (audience, target) = selection;
            var entries = state.SideConversation(GameChannel(audience), target);
            var latest = entries.Reverse().Take(RecentLimit).Reverse().ToArray();
            if (scroll == null || changedAudience || !shown.SequenceEqual(latest))
                BuildHistory(latest, stayAtEnd: changedAudience);
            UpdateUnread();
            displayed = selection;
            stateRevision = state.Revision;
        }
        // Players come into and leave Nearby range without a chat event.
        else if (++peerRefreshAge >= PeerRefreshFrames)
            UpdateUnread();
        UpdateChannelButtons();
        if (composing)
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
                HistoryWidth - 5 - Margin,
                () => { },
                "",
                name + ": ",
                CommsPage.AuthorColor(entry.Author ?? name),
                lineHeight,
                showTextShadow: true,
                firstLineInset: (authorStart - Margin) * X
            );
            rows.Add((body, entry.Timestamp.ToLocalTime().ToString("HH:mm")));
        }
        var rowsHeight = rows.Sum(row => row.Body.Size.Y / Y);
        const float viewHeight = HistoryHeight - StatusHeight;
        var content = new CommsSurface(HistoryWidth, Math.Max(viewHeight, 5 + rowsHeight));
        var y = content.Size.Y / Y - rowsHeight;
        rowBounds.Clear();
        foreach (var (body, time) in rows)
        {
            content.Put(body, Margin, y);
            rowBounds.Add((body.Entry, y * Y, y * Y + body.Size.Y));
            var clock = new InkCenteredLabel(
                time,
                0.57f,
                new Color(154, 182, 197),
                (authorStart - Margin - 4) * X,
                body
            );
            // The time starts at the left edge of the buttons and the composer.
            clock.PutAt(content, Margin + clock.Size.X / X / 2, y + body.FirstLineInkCenter / Y);
            y += body.Size.Y / Y;
        }
        if (composing && rows.Count == 0)
            content.Label(
                EmptyText(),
                TextLeft,
                viewHeight - 20,
                HistoryWidth - 20 - Margin,
                0.63f
            );

        history.Controls.Clear();
        scroll = history.Scroll(content, 0, 0, Width - 8, viewHeight);
        if (wasAtEnd || stayAtEnd)
            scroll.SetVerticalScrollbarValue(float.MaxValue);
        else
            scroll.SetVerticalScrollbarValue(oldY);
    }

    private string EmptyText() =>
        Selection.Audience switch
        {
            SideChatAudience.Nearby => "Nearby sends appear here. Replies are Direct whispers.",
            _ => "No recent messages.",
        };

    internal static ChatChannel? GameChannel(SideChatAudience audience) =>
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
        // Commands go to mods and the server, not to the conversation.
        if (CommandReplies.IsCommand(session.Draft(Selection)))
            return state.CanSend(ChatChannel.Global, 0) ? null : "Text chat is unavailable.";
        return audience switch
        {
            SideChatAudience.Direct when target == 0 =>
                "No eligible sender. Choose a channel or a whisper.",
            SideChatAudience.Direct when !state.CanSideWhisper(target) =>
                "Out of range and radio contact. Open Comms with Ctrl+Enter.",
            SideChatAudience.Faction when !state.CanSend(ChatChannel.Faction, target) =>
                "Join a faction to use faction chat.",
            SideChatAudience.Nearby when !state.NearbyAvailable => ChatState.NearbyNeeds,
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
            SideChatAudience.Nearby => "Whisper to Nearby · 200 m or radio",
            _ => "Send to " + audience,
        };
        var text = session.Draft(Selection);
        var unavailable = Unavailable();
        var channel = GameChannel(audience);
        var blocked = channel.HasValue && Rule(channel.Value, text) == GpsSharing.Deny;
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
        recipient.Visible = status == null;
        if (recipient.Text != label)
        {
            recipient.Text = label;
            recipient.SetToolTip(label);
        }
        // A command can be typed into a conversation that is out of reach.
        draft.Enabled = state.CanSend(ChatChannel.Global, 0);
        canSubmit =
            unavailable == null
            && !blocked
            && !string.IsNullOrWhiteSpace(text)
            && text.Length <= ChatState.TextLimit;
        send.Enabled = canSubmit;
    }

    private void Submit()
    {
        if (!canSubmit || !CommsFeature.SideChatEnabled)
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

        if (channel.HasValue && Rule(channel.Value, text) == GpsSharing.Confirm)
            ChatState.ConfirmGps(text, channel.Value, () => Send(key, text));
        else
            Send(key, text);
    }

    private GpsSharing Rule(ChatChannel channel, string text) =>
        state.GpsRule(channel, text, protectGlobalGps: CommsFeature.TerminalEnabled).Rule;

    private void Send((SideChatAudience Audience, long Target) key, string text)
    {
        if (!CommsFeature.SideChatEnabled || state.SideChat != session || key != Selection)
            return;
        var channel = GameChannel(key.Audience);
        var sent =
            CommandReplies.IsCommand(text)
                ? state.SendCommand(
                    channel,
                    key.Target,
                    text,
                    out sendError,
                    protectGlobalGps: CommsFeature.TerminalEnabled
                )
            : channel.HasValue
                ? state.Send(
                    channel.Value,
                    key.Target,
                    text,
                    out sendError,
                    chatCommands: false,
                    protectGlobalGps: CommsFeature.TerminalEnabled
                )
            : state.SendNearby(text, out sendError);
        if (sent)
        {
            state.SentInputs.Push(text);
            if (session.Draft(key) == text)
                session.SaveDraft(key, "");
            // The composer stays open on the conversation until Escape.
            changingDraft = true;
            draft.Text = new StringBuilder();
            changingDraft = false;
        }
        FocusedControl = draft;
        UpdateComposer();
    }
}

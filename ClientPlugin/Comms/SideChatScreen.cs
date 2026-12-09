using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ClientPlugin.Settings;
using Sandbox;
using Sandbox.Game.Gui;
using Sandbox.Game.GUI.HudViewers;
using Sandbox.Game.World;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using static ClientPlugin.Comms.CommsSurface;

namespace ClientPlugin.Comms;

internal sealed class SideChatScreen : MyGuiScreenBase
{
    // Defaults match the stock HUD chat, before any saved resize.
    private const float DefaultWidth = 0.339f / X;
    private const float DefaultHistoryHeight = 0.28f / Y;
    private const float Margin = 8;
    private const float TextLeft = Margin - 2;
    private const float ButtonTop = 3;
    private const float HistoryTop = 44;
    private const float StatusHeight = 17;
    private const float ComposeInset = 8;
    private const float ComposeHeight = 0.032f; // MyGuiScreenChat's textbox height.
    private const float DefaultHistoryBottom = HistoryTop + DefaultHistoryHeight;
    private const float DefaultComposeTop = DefaultHistoryBottom + 2;
    private const float DefaultHeight = DefaultComposeTop + ComposeInset + ComposeHeight / Y;
    private const float MinWidth = 200f;
    private const float MinHeight = 160f;
    private const float HandleSize = 10f;
    private const float AuthorStart = 44;
    private const int BackdropAlpha = 26; // 10% of the 8-bit alpha range.
    private const float ButtonSize = 32;
    private const float ButtonStep = 36;
    private const float AvatarSize = 27;
    private const int PeerRefreshFrames = 30;

    private static readonly Color SelectedColor = new(255, 204, 51);
    private static readonly Color UnreadColor = new(0, 229, 255);
    private const string BlankTexture = @"Textures\GUI\Blank.dds";
    private const float DividerX = Margin + 3 * ButtonStep + 2;
    private const float DirectX = DividerX + 9;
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
    private CommsSurface content;
    private MyGuiControlLabel emptyHistory;
    private readonly List<HistoryRow> historyRows = new();
    private ChatEntry[] shown = Array.Empty<ChatEntry>();
    private (float Left, float Top, float Right, float Bottom) lastScreen;
    private (long Peer, string Name, string Texture, bool Unread, bool Selected)[] quick =
        Array.Empty<(long, string, string, bool, bool)>();
    private int peerRefreshAge;
    private (SideChatAudience Audience, long Target) displayed;
    private int stateRevision = -1;
    private bool builtWindow;
    private int builtHistory;
    private bool changingDraft;
    private bool canSubmit;
    private Action pending;
    private string sendError;
    private float fade = 1f;
    private float scrollTarget = -1f;
    private bool escaped;
    private float width;
    private float height;
    private float historyHeight;
    private float historyBottom;
    private float composeTop;
    private float contentWidth;
    private float historyWidth;
    private int quickSlots;
    private bool resizing;
    private ResizeEdge resizeEdge;
    private (float Left, float Top, float Width, float Height) resizeStart;

    private enum ResizeEdge
    {
        None,
        Left,
        Right,
        Top,
        Bottom,
    }

    // One rendered message. The clock is a separate control placed beside it.
    private sealed class HistoryRow
    {
        internal CommsPage.SelectableMessage Body;
        internal InkCenteredLabel Clock;
    }

    // The open composer, for mods that ask whether the chat input is open.
    private static SideChatScreen composer;

    internal static bool ComposerVisible => composer?.draft.Visible == true;

    private (SideChatAudience Audience, long Target) Selection =>
        composing ? session.Selection : session.PublicSelection;

    private static int HistoryLimit =>
        Math.Max(24, Math.Min(1000, Config.Current.SideChatHistory));

    internal bool IsCurrentSession => state.SideChat == session;

    internal SideChatScreen(ChatState state, bool composing = true)
        : this(state, composing, InitialBounds()) { }

    private SideChatScreen(
        ChatState state,
        bool composing,
        (Vector2 Center, Vector2 Size) bounds
    )
        : base(bounds.Center, null, bounds.Size)
    {
        this.composing = composing;
        this.state = state;
        session = state.SideChat;
        width = bounds.Size.X / X;
        height = bounds.Size.Y / Y;
        UpdateMetrics();
        builtWindow = Config.Current.SideChatWindow;
        builtHistory = HistoryLimit;
        EnabledBackgroundFade = false;
        CanHideOthers = false;
        DrawMouseCursor = true;
        m_closeOnEsc = true;
        panel = new CommsSurface(width, height) { Name = "BetterSideChat" };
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
        direct = panel.Block(DirectX, ButtonTop, quickSlots * ButtonStep, ButtonSize);
        history = panel.Block(0, HistoryTop, width, historyHeight);
        history.Name = "BetterSideChatTranscript";

        if (!composing)
            return;

        recipient = panel.Label(
            "",
            TextLeft,
            historyBottom - StatusHeight,
            contentWidth,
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
        var draftWidth = width * X - 2 * inset - gap - sendSize.X;
        draft = panel.Put(
            new CommsDraft(
                new Vector2(draftWidth, ComposeHeight),
                session.Draft(Selection),
                HudOpacity
            ),
            inset / X,
            composeTop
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
            composeTop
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
        feedback = panel.Label(
            "",
            TextLeft,
            historyBottom - StatusHeight,
            contentWidth,
            0.62f
        );
        feedback.Name = "BetterSideChatFeedback";

        Refresh();
        FocusedControl = draft.Enabled ? draft : null;
        composer = this;
        // Keeps the stock HUD chat's idle time at zero while the input is open.
        MyHud.Chat.ChatOpened();
    }

    private static (Vector2 Center, Vector2 Size) InitialBounds()
    {
        var bounds = SavedBounds();
        return (
            new Vector2(bounds.Left + bounds.Width / 2f, bounds.Top + bounds.Height / 2f),
            new Vector2(bounds.Width, bounds.Height)
        );
    }

    private static (float Left, float Top, float Width, float Height) SavedBounds()
    {
        var defaultSize = new Vector2(DefaultWidth * X, DefaultHeight * Y);
        var defaultTopLeft = DefaultTopLeft();
        var left = Config.Current.SideChatLeft;
        var top = Config.Current.SideChatTop;
        var width = Config.Current.SideChatWidth;
        var height = Config.Current.SideChatHeight;
        if (left < -0.5f || top < -0.5f || width <= 0f || height <= 0f)
        {
            left = defaultTopLeft.X;
            top = defaultTopLeft.Y;
            width = defaultSize.X;
            height = defaultSize.Y;
        }

        return ClampBounds(left, top, width, height);
    }

    private static (float Left, float Top, float Right, float Bottom) FullscreenBounds()
    {
        var gui = MyGuiManager.GetSafeGuiRectangle();
        var full = MyGuiManager.GetFullscreenRectangle();
        return (
            (full.Left - gui.Left) / (float)gui.Width,
            (full.Top - gui.Top) / (float)gui.Height,
            (full.Right - gui.Left) / (float)gui.Width,
            (full.Bottom - gui.Top) / (float)gui.Height
        );
    }

    private static (float Left, float Top, float Width, float Height) ClampBounds(
        float left,
        float top,
        float width,
        float height
    )
    {
        var screen = FullscreenBounds();
        width = MathHelper.Clamp(width, MinWidth * X, screen.Right - screen.Left);
        height = MathHelper.Clamp(height, MinHeight * Y, screen.Bottom - screen.Top);
        left = MathHelper.Clamp(left, screen.Left, screen.Right - width);
        top = MathHelper.Clamp(top, screen.Top, screen.Bottom - height);
        return (left, top, width, height);
    }

    private static Vector2 DefaultTopLeft()
    {
        // The bottom left corner of the stock HUD chat, as MyGuiScreenHudSpace.Draw places it.
        var hud = new Vector2(0.014f, 0.81f);
        var corner =
            MyGuiScreenHudBase.ConvertHudToNormalizedGuiPosition(ref hud)
            + new Vector2(0.002f, -0.07f);
        return corner - Units(0, DefaultHistoryBottom);
    }

    private void UpdateMetrics()
    {
        historyHeight = height - HistoryTop - 2f - ComposeInset - ComposeHeight / Y;
        historyBottom = HistoryTop + historyHeight;
        composeTop = historyBottom + 2f;
        contentWidth = width - 2f * Margin;
        historyWidth = contentWidth - 14f;
        quickSlots = Math.Max(1, (int)((width - Margin - DirectX) / ButtonStep));
    }

    private (float Left, float Top, float Width, float Height) CurrentBounds()
    {
        var size = Size ?? Units(width, height);
        var topLeft = GetPositionAbsoluteTopLeft();
        return (topLeft.X, topLeft.Y, size.X, size.Y);
    }

    // Geometry only, so a drag can resize without rebuilding the transcript.
    private void ApplyBounds(float left, float top, float newWidth, float newHeight)
    {
        var bounds = ClampBounds(left, top, newWidth, newHeight);
        Size = new Vector2(bounds.Width, bounds.Height);
        m_position = new Vector2(
            bounds.Left + bounds.Width / 2f,
            bounds.Top + bounds.Height / 2f
        );
        width = bounds.Width / X;
        height = bounds.Height / Y;
        UpdateMetrics();
        LayoutControls();
    }

    // Once the drag ends, rebuild the rows and the peer strip for the new width.
    private void CommitBounds()
    {
        quick = Array.Empty<(long, string, string, bool, bool)>();
        direct.Controls.Clear();
        BuildHistory(shown, stayAtEnd: true);
        UpdateUnread();
    }

    private void LayoutControls()
    {
        panel.SetSize(width, height);
        direct.SetSize(quickSlots * ButtonStep, ButtonSize);
        panel.Move(direct, DirectX, ButtonTop);
        history.SetSize(width, historyHeight);
        panel.Move(history, 0f, HistoryTop);
        // Keep the viewport with the window while a drag changes its size.
        if (scroll != null)
            scroll.Size = Units(width - 8, historyHeight - StatusHeight);
        if (!composing)
            return;

        recipient.SetMaxWidth(Units(contentWidth, 0f).X);
        panel.Move(recipient, TextLeft, historyBottom - StatusHeight);
        feedback.SetMaxWidth(Units(contentWidth, 0f).X);
        panel.Move(feedback, TextLeft, historyBottom - StatusHeight);

        var guiPixels = MyGuiManager.GetScreenSizeFromNormalizedSize(Vector2.One);
        var aspect = guiPixels.Y / guiPixels.X;
        var inset = ComposeInset * Y * aspect;
        var gap = inset / 2f;
        var sendSize = new Vector2(ComposeHeight * aspect, ComposeHeight);
        var draftWidth = width * X - 2f * inset - gap - sendSize.X;
        draft.Size = new Vector2(draftWidth, ComposeHeight);
        panel.Move(draft, inset / X, composeTop);
        send.Size = sendSize;
        panel.Move(send, (inset + draftWidth + gap) / X, composeTop);
    }

    private void SaveBounds()
    {
        var bounds = CurrentBounds();
        Config.Current.SideChatLeft = bounds.Left;
        Config.Current.SideChatTop = bounds.Top;
        Config.Current.SideChatWidth = bounds.Width;
        Config.Current.SideChatHeight = bounds.Height;
        ConfigStorage.Save(Config.Current);
        CommsFeature.InvalidatePassiveSideChat();
    }

    private bool HandleResize()
    {
        if (!composing || !Config.Current.SideChatWindow || !Config.Current.SideChatResize)
            return false;

        var input = MyInput.Static;
        if (resizing)
        {
            if (input.IsMouseReleased(MyMouseButtonsEnum.Left))
            {
                resizing = false;
                CommitBounds();
                SaveBounds();
                return true;
            }

            var mouse = MyGuiManager.MouseCursorPosition;
            var start = resizeStart;
            var screen = FullscreenBounds();
            var minWidth = MinWidth * X;
            var minHeight = MinHeight * Y;
            var left = start.Left;
            var top = start.Top;
            var width = start.Width;
            var height = start.Height;
            switch (resizeEdge)
            {
                case ResizeEdge.Left:
                    left = Math.Max(
                        screen.Left,
                        Math.Min(mouse.X, start.Left + start.Width - minWidth)
                    );
                    width = start.Left + start.Width - left;
                    break;
                case ResizeEdge.Right:
                    width = Math.Max(
                        minWidth,
                        Math.Min(screen.Right - start.Left, mouse.X - start.Left)
                    );
                    break;
                case ResizeEdge.Top:
                    top = Math.Max(
                        screen.Top,
                        Math.Min(mouse.Y, start.Top + start.Height - minHeight)
                    );
                    height = start.Top + start.Height - top;
                    break;
                case ResizeEdge.Bottom:
                    height = Math.Max(
                        minHeight,
                        Math.Min(screen.Bottom - start.Top, mouse.Y - start.Top)
                    );
                    break;
            }

            ApplyBounds(left, top, width, height);
            return true;
        }

        if (!input.IsNewMousePressed(MyMouseButtonsEnum.Left))
            return false;
        var edge = EdgeAt(MyGuiManager.MouseCursorPosition);
        if (edge == ResizeEdge.None)
            return false;
        resizing = true;
        resizeEdge = edge;
        resizeStart = CurrentBounds();
        return true;
    }

    private ResizeEdge EdgeAt(Vector2 mouse)
    {
        var bounds = CurrentBounds();
        var handle = Units(HandleSize, HandleSize);
        var right = bounds.Left + bounds.Width;
        var bottom = bounds.Top + bounds.Height;
        if (
            mouse.X < bounds.Left - handle.X
            || mouse.X > right + handle.X
            || mouse.Y < bounds.Top - handle.Y
            || mouse.Y > bottom + handle.Y
        )
            return ResizeEdge.None;

        var leftDistance = Math.Abs(mouse.X - bounds.Left);
        var rightDistance = Math.Abs(mouse.X - right);
        var topDistance = Math.Abs(mouse.Y - bounds.Top);
        var bottomDistance = Math.Abs(mouse.Y - bottom);
        if (
            leftDistance <= handle.X
            && leftDistance <= rightDistance
            && leftDistance <= topDistance
            && leftDistance <= bottomDistance
        )
            return ResizeEdge.Left;
        if (
            rightDistance <= handle.X
            && rightDistance <= leftDistance
            && rightDistance <= topDistance
            && rightDistance <= bottomDistance
        )
            return ResizeEdge.Right;
        if (topDistance <= handle.Y && topDistance <= bottomDistance)
            return ResizeEdge.Top;
        if (bottomDistance <= handle.Y)
            return ResizeEdge.Bottom;
        return ResizeEdge.None;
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
        AnimateScroll();
        return true;
    }

    public override void HandleInput(bool receivedFocusInThisUpdate)
    {
        var input = MyInput.Static;
        var shift = input.IsAnyShiftKeyPressed();
        var control = input.IsAnyCtrlKeyPressed();
        if (HandleResize())
            return;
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
            var pageUp = input.IsNewKeyPressed(MyKeys.PageUp);
            if (draft.HasFocus && !control && !shift && (pageUp || input.IsNewKeyPressed(MyKeys.PageDown)))
            {
                ScrollHistory(pageUp ? -1 : 1);
                return;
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
                    (int)Math.Round(MyGuiManager.GetScreenSizeFromNormalizedSize(Units(0, units)).Y)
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
        resizing = false;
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
        if (Config.Current.SideChatWindow)
        {
            DrawWindow(0f, draft?.Visible == true ? height : historyBottom, alpha);
            return;
        }

        var backdropHeight =
            draft?.Visible == true
                ? (composeTop + ComposeInset) * Y + ComposeHeight
                : historyBottom * Y;
        MyGuiManager.DrawSpriteBatch(
            BlankTexture,
            GetPositionAbsoluteTopLeft(),
            new Vector2(width * X, backdropHeight),
            new Color(16, 26, 32, (int)Math.Round(BackdropAlpha * alpha)),
            TopLeft
        );
    }

    // A clean window behind the passive transcript and the open composer.
    private void DrawWindow(float top, float bottom, float alpha)
    {
        if (alpha <= 0f || bottom <= top)
            return;
        SideChatWindow.Draw(
            GetPositionAbsoluteTopLeft() + Units(0, top),
            Units(width, bottom - top),
            alpha
        );
    }

    internal void DrawPassive()
    {
        // A resolution, aspect or safe-area change moves the saved bounds.
        var screen = FullscreenBounds();
        if (screen != lastScreen)
        {
            lastScreen = screen;
            var bounds = SavedBounds();
            ApplyBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        }
        Refresh();
        // Outside compose mode the strip shows only while a whisper or another tab is unread.
        // Draw the transcript alone otherwise: a visibility change on the
        // strip would not reach a panel that is drawn without being updated.
        // With the window off, the closed panel has no backdrop, like the stock
        // chat, and the transcript fades out a while after the last message.
        fade = state.TranscriptHidden
            ? 0f
            : HudFade.Next(fade, state.IdleMilliseconds, MyHudControlChat.FADE_OUT_TIME);
        var strip =
            quick.Any(slot => slot.Unread) || channelButtons.Any(tab => tab.HasUnreadBorder);
        var historyVisible = fade > 0f && shown.Length > 0;
        if (Config.Current.SideChatWindow && (strip || historyVisible))
        {
            var top = strip ? 0f : HistoryTop - 4f;
            var bottom =
                historyVisible
                    ? historyBottom - StatusHeight + 4f
                    : ButtonTop + ButtonSize + 4f;
            DrawWindow(top, bottom, historyVisible ? fade : 1f);
        }
        if (strip)
            foreach (var control in panel.Controls.GetVisibleControls())
                if (control != history)
                    control.Draw(1f, 1f);
        if (fade > 0f)
            history.Draw(fade, fade);
    }

    private void DrawResizeHandles()
    {
        if (!composing || !Config.Current.SideChatWindow || !Config.Current.SideChatResize)
            return;

        var bounds = CurrentBounds();
        var handleColor = Config.Current.SideChatBorder
            ? Config.Current.SideChatBorderColor
            : new Color(200, 210, 215);
        var hover = EdgeAt(MyGuiManager.MouseCursorPosition) != ResizeEdge.None;
        var alpha = (int)Math.Round(
            (hover ? 245f : 225f) * Math.Max(0.45f, Config.Current.SideChatWindowOpacity / 100f)
        );
        var ink = new Color(handleColor.R, handleColor.G, handleColor.B, alpha);
        var horizontal = MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(28, 4));
        var vertical = MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(4, 28));
        var centerX = bounds.Left + bounds.Width / 2f;
        var centerY = bounds.Top + bounds.Height / 2f;

        void Grip(float x, float y, Vector2 size) =>
            MyGuiManager.DrawRectangle(
                new Vector2(x - size.X / 2f, y - size.Y / 2f),
                size,
                ink
            );

        Grip(centerX, bounds.Top + horizontal.Y / 2f, horizontal);
        Grip(centerX, bounds.Top + bounds.Height - horizontal.Y / 2f, horizontal);
        Grip(bounds.Left + vertical.X / 2f, centerY, vertical);
        Grip(bounds.Left + bounds.Width - vertical.X / 2f, centerY, vertical);
    }

    public override bool Draw()
    {
        DrawBackdrop(m_transitionAlpha);
        DrawResizeHandles();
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
        var spare = quickSlots - Math.Min(quickSlots, strip.Count(unread.Contains));
        var next = strip
            .Where(peer => unread.Contains(peer) || spare-- > 0)
            .Take(quickSlots)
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
        var window = Config.Current.SideChatWindow;
        var changedWindow = window != builtWindow;
        if (changedWindow)
            builtWindow = window;
        var history = HistoryLimit;
        var changedHistory = history != builtHistory;
        if (changedHistory)
            builtHistory = history;
        if (changedAudience || changedWindow || changedHistory || stateRevision != state.Revision)
        {
            var (audience, target) = selection;
            var entries = state.SideConversation(GameChannel(audience), target);
            var latest = entries.Reverse().Take(history).Reverse().ToArray();
            if (scroll == null || changedAudience || changedWindow || changedHistory)
                BuildHistory(latest, stayAtEnd: true);
            else if (!shown.SequenceEqual(latest))
            {
                var overlap = HistoryOverlap(shown, latest);
                if (overlap < 0 || overlap == latest.Length)
                    BuildHistory(latest, stayAtEnd: false);
                else
                    AppendHistory(latest, overlap);
            }
            UpdateUnread();
            displayed = selection;
            stateRevision = state.Revision;
        }
        // Players come into and leave Nearby range without a chat event.
        else if (++peerRefreshAge >= PeerRefreshFrames)
            UpdateUnread();
        UpdateChannelButtons();
        ApplyScrollbarColor();
        if (composing)
            UpdateComposer();
    }

    private void ApplyScrollbarColor()
    {
        if (scroll == null)
            return;
        var bar = Config.Current.SideChatScrollbarColor;
        scroll.ColorMask = new Color(bar.R, bar.G, bar.B, 255).ToVector4();
    }

    private void ScrollHistory(int direction)
    {
        if (scroll == null)
            return;
        var page = scroll.Size.Y * 0.5f;
        var max = Math.Max(0f, scroll.ScrolledControl.Size.Y - scroll.Size.Y);
        scrollTarget = MathHelper.Clamp(
            scroll.ScrollbarVPosition + direction * page,
            0f,
            max
        );
    }

    private void AnimateScroll()
    {
        if (scrollTarget < 0f || scroll == null)
            return;
        var current = scroll.ScrollbarVPosition;
        var next = MathHelper.Lerp(current, scrollTarget, 0.35f);
        if (Math.Abs(next - scrollTarget) < 0.001f)
        {
            next = scrollTarget;
            scrollTarget = -1f;
        }
        scroll.SetVerticalScrollbarValue(next);
    }

    private void BuildHistory(ChatEntry[] messages, bool stayAtEnd)
    {
        scrollTarget = -1f;
        var oldY = scroll?.ScrollbarVPosition ?? 0;
        var showTextShadow = !Config.Current.SideChatWindow;
        var wasAtEnd =
            scroll == null || scroll.ScrolledControl.Size.Y - scroll.Size.Y - oldY < 0.005f;
        shown = messages;
        var lineHeight = CommsPage.SelectableMessage.NativeLineHeight;
        historyRows.Clear();
        foreach (var entry in messages)
            historyRows.Add(CreateRow(entry, lineHeight, showTextShadow));

        var viewHeight = historyHeight - StatusHeight;
        content = new CommsSurface(historyWidth, viewHeight);
        foreach (var row in historyRows)
        {
            content.Controls.Add(row.Body);
            content.Controls.Add(row.Clock);
        }
        emptyHistory = null;
        history.Controls.Clear();
        scroll = history.Scroll(content, 0, 0, width - 8, viewHeight);
        LayoutRows();
        if (composing && historyRows.Count == 0)
            emptyHistory = content.Label(
                EmptyText(),
                TextLeft,
                viewHeight - 20,
                historyWidth - 20 - Margin,
                0.63f
            );
        ApplyScrollbarColor();
        if (wasAtEnd || stayAtEnd)
            scroll.SetVerticalScrollbarValue(float.MaxValue);
        else
            scroll.SetVerticalScrollbarValue(oldY);
    }

    // Adds only the rows a new message needs. The common case costs one row,
    // not the whole transcript, and drops the oldest row at the limit.
    private void AppendHistory(ChatEntry[] latest, int overlap)
    {
        var showTextShadow = !Config.Current.SideChatWindow;
        var oldY = scroll.ScrollbarVPosition;
        var wasAtEnd =
            scroll.ScrolledControl.Size.Y - scroll.Size.Y - oldY < 0.005f;
        var removed = 0f;
        var drop = historyRows.Count - overlap;
        for (var index = 0; index < drop; index++)
        {
            var row = historyRows[index];
            content.Controls.Remove(row.Body);
            content.Controls.Remove(row.Clock);
            removed += row.Body.Size.Y;
        }
        if (drop > 0)
            historyRows.RemoveRange(0, drop);
        if (emptyHistory != null)
        {
            content.Controls.Remove(emptyHistory);
            emptyHistory = null;
        }

        var lineHeight = CommsPage.SelectableMessage.NativeLineHeight;
        for (var index = overlap; index < latest.Length; index++)
        {
            var row = CreateRow(latest[index], lineHeight, showTextShadow);
            content.Controls.Add(row.Body);
            content.Controls.Add(row.Clock);
            historyRows.Add(row);
        }
        shown = latest;
        LayoutRows();
        if (wasAtEnd)
            scroll.SetVerticalScrollbarValue(float.MaxValue);
        else
            scroll.SetVerticalScrollbarValue(Math.Max(0f, oldY - removed));
    }

    private HistoryRow CreateRow(ChatEntry entry, float lineHeight, bool showTextShadow)
    {
        var name = entry.Sender != 0 && entry.Sender == state.OwnIdentity ? "You" : entry.Author;
        var body = new CommsPage.SelectableMessage(
            entry,
            historyWidth - 5 - Margin,
            () => { },
            "",
            name + ": ",
            CommsPage.AuthorColor(entry.Author ?? name),
            lineHeight,
            showTextShadow: showTextShadow,
            firstLineInset: (AuthorStart - Margin) * X
        );
        var clock = new InkCenteredLabel(
            entry.Timestamp.ToLocalTime().ToString("HH:mm"),
            0.57f,
            new Color(154, 182, 197),
            (AuthorStart - Margin - 4) * X,
            body
        );
        return new HistoryRow { Body = body, Clock = clock };
    }

    // Positions every row for the current content height. The rows are
    // bottom-aligned while they fit and scroll from the top once they do not.
    private void LayoutRows()
    {
        var viewHeight = historyHeight - StatusHeight;
        var rowsHeight = historyRows.Sum(row => row.Body.Size.Y / Y);
        var height = Math.Max(viewHeight, 5 + rowsHeight);
        content.Size = Units(historyWidth, height);
        var y = height - rowsHeight;
        rowBounds.Clear();
        foreach (var row in historyRows)
        {
            var body = row.Body;
            body.Position = Units(Margin, y) - content.Size / 2f;
            body.OriginAlign = TopLeft;
            rowBounds.Add((body.Entry, y * Y, y * Y + body.Size.Y));
            row.Clock.Position =
                Units(Margin + row.Clock.Size.X / X / 2, y + body.FirstLineInkCenter / Y)
                - content.Size / 2f;
            row.Clock.OriginAlign =
                MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER;
            y += body.Size.Y / Y;
        }
    }

    // How many rows at the start of latest continue the end of shown.
    // New messages append, so the newest alignment is one of the first few.
    private static int HistoryOverlap(ChatEntry[] shown, ChatEntry[] latest)
    {
        var first = Math.Max(0, shown.Length - latest.Length);
        var last = Math.Min(shown.Length - 1, first + 32);
        for (var offset = first; offset <= last; offset++)
        {
            var length = shown.Length - offset;
            var same = true;
            for (var index = 0; index < length; index++)
            {
                if (!shown[offset + index].Equals(latest[index]))
                {
                    same = false;
                    break;
                }
            }
            if (same)
                return length;
        }
        return -1;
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

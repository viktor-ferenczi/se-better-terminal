using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Sandbox.Game.Gui;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage;
using VRage.Game;
using VRage.Game.Localization;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using static ClientPlugin.Comms.CommsSurface;

namespace ClientPlugin.Comms;

internal sealed partial class CommsPage
{
    private const float NormalRowInset = 6;
    private const float NormalHeader = 22;
    private const float CompactAuthorStart = 44;
    private const float CompactContinuation = 9;
    private const float SeparatorHeight = 43;
    private const int TranscriptWindow = 140;
    private static readonly Color TimestampColor = new Color(154, 182, 197);

    // Red font swatch from the installed game's Content/Data/Fonts.sbc.
    private static readonly Vector4 UnreadColor = new Color(227, 65, 65).ToVector4();
    private static readonly Color[] AuthorPalette =
    {
        new Color(255, 193, 191),
        new Color(255, 215, 149),
        new Color(242, 230, 150),
        new Color(195, 236, 164),
        new Color(166, 235, 203),
        new Color(160, 226, 242),
        new Color(177, 208, 255),
        new Color(209, 196, 255),
        new Color(238, 189, 244),
        new Color(255, 194, 220),
        new Color(235, 214, 191),
    };

    internal static Color AuthorColor(string username)
    {
        // Ordinal FNV-1a over UTF-16 code units. String.GetHashCode is process-dependent.
        var hash = 2166136261u;
        foreach (var character in username ?? "")
            hash = unchecked((hash ^ character) * 16777619u);
        return AuthorPalette[hash % (uint)AuthorPalette.Length];
    }

    private void BuildSearch()
    {
        var top = expanded ? WarningComposerTop : NormalComposerTop;
        var panel = conversation.Block(
            Right - SearchWidth,
            HistoryTop,
            SearchWidth,
            top - HistoryTop
        );
        searchPane = panel;
        panel.Heading("Find in " + Title, 0, 0, SearchWidth);
        var close = panel.Button("", SearchWidth - 28, 2, 26, 26, () => Defer(ToggleSearch));
        close.VisualStyle = MyGuiControlButtonStyleEnum.Close;
        close.Name = "BetterChatCloseSearch";
        close.SetToolTip("Close message search");
        messageQuery = panel.Search(
            query,
            0,
            39,
            SearchWidth,
            34,
            "BetterChatMessageSearch",
            "Find messages",
            value =>
            {
                query = value;
                BuildTranscript(true);
            }
        );
        panel.Label("From", 1, 88, 49, 0.64f);
        authorQuery = panel.Put(
            new MyGuiControlTextbox(defaultText: author, maxLength: 64)
            {
                Size = Units(180, 34),
                Name = "BetterChatAuthorFilter",
            },
            51,
            81
        );
        authorQuery.SetToolTip("Filter by author name");
        panel.Check(
            "Has GPS",
            0,
            124,
            gpsOnly,
            value =>
            {
                gpsOnly = value;
                BuildTranscript(true);
            }
        );
        panel.Label("Has GPS", 44, 128, 80, 0.62f);
        searchRows = panel.Block(0, 163, SearchWidth, top - 250);
        authorQuery.TextChanged += box =>
        {
            author = box.Text;
            BuildTranscript(true);
        };
    }

    private bool IsOwnMessage(ChatEntry entry) =>
        entry.Sender != 0 && entry.Sender == state.OwnIdentity;

    private string Author(ChatEntry entry) => IsOwnMessage(entry) ? "You" : entry.Author;

    private string Username(ChatEntry entry) =>
        IsOwnMessage(entry) ? state.PlayerName(entry.Sender) : entry.Author;

    private bool Matches(ChatEntry message)
    {
        if (gpsOnly && !ChatState.HasGps(message.Text))
            return false;
        if (!IsOwnMessage(message))
            return QueryMatches(query, message.Text, message.Author)
                && QueryMatches(author, message.Author);

        var name = Username(message);
        var platform = state.LocalPlatformName;
        var steam = state.LocalSteamName;
        return QueryMatches(query, message.Text, "You", name, platform, steam)
            && QueryMatches(author, "You", name, platform, steam);
    }

    private void BuildTranscript(bool preserveScroll)
    {
        var entries = state.Conversation(channel, target).ToList();
        var priorY = historyScroll?.ScrollbarVPosition ?? 0;
        var previousFocus = screen.FocusedControl as SelectableMessage;
        if (previousFocus != null && previousFocus.IsSelecting)
            return;

        if (unreadBoundary != null && state.HasSentSince(channel, target, visitStart))
        {
            unreadBoundary = null;
            showUnreadWindow = false;
        }

        transcriptDay = DateTime.Today;
        transcript.Controls.Clear();
        var width = transcript.Size.X / X - 12;
        var height = transcript.Size.Y / Y;
        var cut = Math.Max(0, entries.Count - TranscriptWindow);
        var selectedIndex = focusedMessage == null ? -1 : entries.IndexOf(focusedMessage);
        var unreadIndex = unreadBoundary == null ? -1 : entries.IndexOf(unreadBoundary);
        var anchor =
            selectedIndex >= 0 ? selectedIndex
            : showUnreadWindow ? unreadIndex
            : -1;
        if (anchor >= 0 && anchor < cut)
            cut = Math.Max(0, anchor - (selectedIndex >= 0 ? 40 : 4));
        var visible = entries.Skip(cut).Take(TranscriptWindow).ToArray();
        var showUnread = unreadIndex >= cut && unreadIndex < cut + visible.Length;
        // A header at the start of a clipped window can repeat an existing day.
        var mergeUnread =
            showUnread
            && (
                unreadIndex == 0
                || LocalDay(entries[unreadIndex]) != LocalDay(entries[unreadIndex - 1])
            );
        var showLatest = cut + visible.Length < entries.Count;
        const float latestHeight = 33;
        var scrollHeight = showLatest ? height - latestHeight : height;

        var compact = state.Options.CompactTranscript;
        var inset = compact ? 0 : NormalRowInset;
        var rowWidth = width - inset;
        var textTop = compact ? 0 : NormalHeader;
        var lineHeight = SelectableMessage.NativeLineHeight;
        var tileHeight = Units(0, NormalHeader).Y + lineHeight;
        var tilePixels = MyGuiManager.GetScreenSizeFromNormalizedSize(new Vector2(0, tileHeight)).Y;
        var avatarPixels = (int)Math.Ceiling(tilePixels);
        var tileWidth =
            MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(tilePixels, 0)).X / X;
        var textLeft = compact ? CompactAuthorStart : tileWidth + 12;
        var tileLeft = (textLeft - tileWidth - inset) / 2;
        var rows = visible
            .Select(entry =>
            {
                var inlineCopy =
                    ReferenceEquals(entry, focusedMessage) && (!search || !Matches(entry));
                var messageWidth = rowWidth - textLeft - 11 - (inlineCopy && compact ? 132 : 0);
                var color = AuthorColor(Username(entry));
                var message = new SelectableMessage(
                    entry,
                    messageWidth,
                    () => Defer(() => FocusMessage(entry)),
                    search ? query : "",
                    compact ? Author(entry) + ": " : "",
                    color,
                    lineHeight
                );
                var height = textTop + message.Size.Y / Y + (compact ? 0 : 10);
                return (Message: message, Height: height, Color: color, InlineCopy: inlineCopy);
            })
            .ToArray();
        var dates = 0;
        for (var index = 0; index < visible.Length; index++)
        {
            if (index == 0 || LocalDay(visible[index]) != LocalDay(visible[index - 1]))
                dates++;
        }

        var separators = dates + (showUnread && !mergeUnread ? 1 : 0);
        var content = new CommsSurface(
            width,
            Math.Max(scrollHeight, rows.Sum(row => row.Height) + SeparatorHeight * separators + 43)
        );
        var y = 0f;
        if (cut > 0)
        {
            content.Label("Find messages to open earlier history", 16, 6, width - 20, 0.57f);
            y += 22;
        }
        if (visible.Length == 0)
            content.Label("No messages in this conversation", 16, 13, width - 20, 0.62f);

        var rejoin = state.OldestLive;
        float jumpY = -1;
        float unreadY = -1;
        SelectableMessage replacement = null;
        for (var index = 0; index < visible.Length; index++)
        {
            var entry = visible[index];
            var day = LocalDay(entry);
            var firstUnread = cut + index == unreadIndex;
            if (index == 0 || day != LocalDay(visible[index - 1]))
            {
                var caption =
                    day == transcriptDay ? "Today"
                    : day == transcriptDay.AddDays(-1) ? "Yesterday"
                    : day.ToString("d");
                if (firstUnread && mergeUnread)
                    unreadY = y;
                AddTranscriptSeparator(
                    content,
                    width,
                    y,
                    caption,
                    date: true,
                    unread: firstUnread && mergeUnread
                );
                y += SeparatorHeight;
            }

            if (
                index > 0
                && rejoin.HasValue
                && entry.Timestamp >= rejoin.Value
                && visible[index - 1].Timestamp < rejoin.Value
            )
            {
                content.Label("Current visit", 16, y + 3, width - 20, 0.58f);
                y += 21;
            }

            if (firstUnread && !mergeUnread)
            {
                unreadY = y;
                AddTranscriptSeparator(content, width, y, "Unread", date: false, unread: true);
                y += SeparatorHeight;
            }

            var focused = ReferenceEquals(entry, focusedMessage);
            var data = rows[index];
            var row = content.Block(inset, y, rowWidth, data.Height);
            row.Name = "BetterChatTranscriptRow";
            if (focused)
            {
                var highlight = row.Block(
                    0,
                    0,
                    rowWidth,
                    data.Height,
                    MyGuiConstants.TEXTURE_RECTANGLE_DARK_BORDER_ACTIVE
                );
                highlight.Name = "BetterChatSelectedMessage";
            }
            var time = entry.Timestamp.ToLocalTime().ToString("HH:mm");
            MyGuiControlLabel clock;
            if (compact)
            {
                var stamp = new InkCenteredLabel(
                    time,
                    0.57f,
                    TimestampColor,
                    textLeft * X,
                    data.Message
                );
                stamp.PutAt(row, textLeft / 2, data.Message.FirstLineInkCenter / Y);
                clock = stamp;
            }
            else
            {
                var available = rowWidth - textLeft - (data.InlineCopy ? 149 : 20);
                var authorWidth = available - 55;
                var author = row.Label(Author(entry), textLeft, 0, authorWidth, 0.68f, "White");
                author.Name = "BetterChatAuthor";
                author.ColorMask = data.Color.ToVector4();
                var glyphs = ChatArt.GlyphBounds(author);
                // The White atlas includes a transparent margin in the glyph
                // quad. Align with the cap ink rather than that padded quad.
                var tileTop = (glyphs.Y + 0.27f * glyphs.Height) / Y;
                AddAvatar(
                    row,
                    entry,
                    data.Color,
                    tileLeft,
                    tileTop,
                    tileWidth,
                    tileHeight / Y,
                    avatarPixels
                );
                clock = row.Label(
                    time,
                    textLeft + Math.Min(author.Size.X / X, authorWidth) + 8,
                    2,
                    47,
                    0.57f,
                    "White"
                );
            }
            clock.Name = "BetterChatTimestamp";
            clock.ColorMask = TimestampColor.ToVector4();
            var message = row.Put(data.Message, textLeft, textTop);
            if (previousFocus?.Entry == entry)
                replacement = message;
            if (focused)
            {
                jumpY = y;
                if (data.InlineCopy)
                {
                    var actionHeight = compact ? lineHeight / Y : 30;
                    row.Button(
                        "Copy message",
                        rowWidth - 132,
                        0,
                        126,
                        actionHeight,
                        () => Copy(entry),
                        scale: 0.57f
                    );
                }
            }
            y += data.Height;
        }

        historyScroll = transcript.Scroll(content, 0, 0, transcript.Size.X / X, scrollHeight);
        if (showLatest)
            transcript.Button(
                "Jump to latest",
                width - 154,
                scrollHeight,
                146,
                latestHeight,
                () => Defer(JumpToLatest)
            );
        if (jumpY >= 0 && !preserveScroll)
            historyScroll.SetVerticalScrollbarValue(Math.Max(0, jumpY - 78) * Y);
        else if (preserveScroll)
            historyScroll.SetVerticalScrollbarValue(priorY);
        else if (showUnreadWindow && unreadY >= 0)
            historyScroll.SetVerticalScrollbarValue(Math.Max(0, unreadY - 78) * Y);
        else
            historyScroll.SetVerticalScrollbarValue(float.MaxValue);

        if (replacement != null && screen.FocusedControl != composer)
            screen.FocusedControl = replacement;
        if (search)
            BuildResults(entries);
    }

    private void JumpToLatest()
    {
        focusedMessage = null;
        showUnreadWindow = false;
        BuildTranscript(false);
        screen.FocusedControl = composer;
    }

    private static DateTime LocalDay(ChatEntry entry) => entry.Timestamp.ToLocalTime().Date;

    private static void AddTranscriptSeparator(
        CommsSurface content,
        float width,
        float y,
        string text,
        bool date,
        bool unread
    )
    {
        var band = content.Block(0, y, width, SeparatorHeight);
        var label = band.Label(text, width / 2, 20, width - 32, 0.64f, unread ? "Red" : "Blue");
        label.OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER;
        label.Name = date ? "BetterChatDate" : "BetterChatUnreadLabel";

        var caption = label.Size.X / X;
        var lineLength = (width - caption) / 2 - 26;
        var lines = band.Put(
            new MyGuiControlSeparatorList
            {
                Name = date ? "BetterChatDateSeparator" : "BetterChatUnreadSeparator",
                Size = band.Size,
            },
            0,
            0
        );
        Vector4? color = unread ? UnreadColor : (Vector4?)null;
        // A zero width selects Keen's one-screen-pixel separator at any UI scale.
        lines.AddHorizontal(Units(16, 20) - lines.Size / 2, lineLength * X, color: color);
        lines.AddHorizontal(
            Units((width + caption) / 2 + 10, 20) - lines.Size / 2,
            lineLength * X,
            color: color
        );
    }

    private void BuildResults(List<ChatEntry> entries)
    {
        var hadFocus = screen.FocusedControl?.Name == "BetterChatSearchResults";
        searchRows.Controls.Clear();
        var results = entries.Where(Matches).Reverse().ToArray();
        searchRows.Heading(
            results.Length + (results.Length == 1 ? " match" : " matches"),
            0,
            0,
            SearchWidth
        );
        if (results.Length == 0)
            return;

        var visible = Math.Min(3, results.Length);
        var list = searchRows.List(
            "BetterChatSearchResults",
            0,
            30,
            SearchWidth,
            visible,
            compact: true,
            scroll: results.Length > visible
        );
        foreach (var result in results)
            list.Items.Add(
                new MyGuiControlListbox.Item(
                    new StringBuilder(
                        Author(result) + "    " + result.Timestamp.ToLocalTime().ToString("HH:mm")
                    ),
                    result.Text,
                    userData: result
                )
            );
        if (focusedMessage != null && list.SelectByUserData(focusedMessage))
            list.ScrollToFirstSelection();
        list.ItemsSelected += control =>
        {
            if (control.GetLastSelected()?.UserData is ChatEntry match)
                Defer(() => FocusMessage(match));
        };
        if (hadFocus)
            screen.FocusedControl = list;

        if (!results.Contains(focusedMessage))
            return;
        var previewTop = Math.Max(74, 30 + list.Size.Y / Y + 8);
        var preview = searchRows.Put(
            new MyGuiControlMultilineText(
                size: Units(225, 54),
                font: "Blue",
                textScale: 0.65f,
                textBoxAlign: TopLeft,
                drawScrollbarH: false,
                drawScrollbarV: true
            ),
            6,
            previewTop
        );
        preview.Name = "BetterChatResultPreview";
        AppendHighlighted(preview, focusedMessage.Text.Replace('\n', ' '), query);
        var selected = focusedMessage;
        searchRows.Button(
            "Copy message",
            SearchWidth - 168,
            previewTop + 56,
            168,
            37,
            () => Copy(selected),
            scale: 0.67f
        );
    }

    private void FocusMessage(ChatEntry message)
    {
        if (ReferenceEquals(focusedMessage, message))
            return;
        focusedMessage = message;
        BuildTranscript(false);
    }

    private static void Copy(ChatEntry entry) => MyVRage.Platform.System.Clipboard = entry.Text;

    internal static Color InitialsBackground(Color authorColor) =>
        Color.Lerp(new Color(18, 30, 38), authorColor, 0.30f);

    private void AddAvatar(
        CommsSurface row,
        ChatEntry entry,
        Color authorColor,
        float left,
        float top,
        float width,
        float height,
        int tilePixels
    )
    {
        var texture = state.Avatar(entry.Sender, tilePixels);
        var tile = row.Block(left, top, width, height);
        tile.Name = texture == null ? "BetterChatInitialsTile" : "BetterChatSteamAvatar";
        var image = tile.Put(
            new MyGuiControlImage(
                size: tile.Size,
                textures: new[]
                {
                    texture ?? state.InitialsTexture(InitialsBackground(authorColor)),
                }
            ),
            0,
            0
        );
        if (texture != null)
            return;

        var initials = new InkCenteredLabel(
            ChatAvatars.Initials(Username(entry)),
            0.68f,
            ChatArt.InitialsColor,
            (width - 8) * X,
            image
        )
        {
            Name = "BetterChatInitials",
        };
        initials.PutAt(tile, width / 2, height / 2);
    }

    private static void AppendHighlighted(
        MyGuiControlMultilineText control,
        string text,
        string query
    )
    {
        var position = 0;
        foreach (var match in SearchHighlights(text, query))
        {
            control.AppendText(text.Substring(position, match.Start - position));
            control.AppendText(
                text.Substring(match.Start, match.End - match.Start),
                "White",
                control.TextScaleWithLanguage,
                MyGuiConstants.LABEL_TEXT_COLOR
            );
            position = match.End;
        }
        control.AppendText(text.Substring(position));
    }

    private static IEnumerable<(int Start, int End)> SearchHighlights(string text, string query)
    {
        var term = query
            .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();
        if (term == null)
            yield break;
        var position = 0;
        while (position < text.Length)
        {
            var match = text.IndexOf(term, position, StringComparison.CurrentCultureIgnoreCase);
            if (match < 0 || match + term.Length > text.Length)
                break;
            position = match + term.Length;
            yield return (match, position);
        }
    }

    internal sealed class SelectableMessage : MyGuiControlMultilineText
    {
        private const float BodyScale = 0.70f;
        private const string BlankTexture = "Textures\\GUI\\Blank.dds";
        private static readonly Vector4 SelectionColor = new Color(53, 75, 91).ToVector4();
        private static readonly System.Reflection.MethodInfo RichLines = AccessTools.Method(
            typeof(MyRichLabel),
            "GetLines"
        );
        private static readonly System.Reflection.PropertyInfo RichLineText = RichLines
            .ReturnType.GetGenericArguments()[0]
            .GetProperty("DebugText");
        private static readonly System.Reflection.PropertyInfo RichLineSize = RichLines
            .ReturnType.GetGenericArguments()[0]
            .GetProperty("Size");
        private static readonly Func<string, StringBuilder, float, float, int> ComputeCharsThatFit =
            AccessTools.MethodDelegate<Func<string, StringBuilder, float, float, int>>(
                AccessTools.Method(typeof(MyGuiManager), "ComputeNumCharsThatFit")
            );
        private readonly Action focus;
        private readonly float lineHeight;
        private readonly List<(int Start, int End, float Indent)> lines = new();

        // The top of each line and the bottom of the last. A glyph taller than the
        // text, like the platform icon in front of a player's name, makes its line taller.
        private readonly List<float> tops = new();
        private int caretFrame;

        internal ChatEntry Entry { get; }
        internal bool IsSelecting => m_selection.Dragging || (HasFocus && m_selection.Length > 0);
        internal float FirstLineInkCenter
        {
            get
            {
                if (lines.Count == 0)
                    return lineHeight / 2;
                var first = lines[0];
                var bounds = ChatArt.MeasureGlyphs(
                    m_text.ToString(first.Start, first.End - first.Start),
                    Font,
                    TextScaleWithLanguage
                );
                return bounds.Height == 0
                    ? lineHeight / 2
                    : MyGuiManager.GetNormalizedSizeFromScreenSize(bounds.Center).Y;
            }
        }

        internal static float NativeLineHeight =>
            MyGuiManager
                .MeasureString(
                    "Blue",
                    LineHeightMeasure,
                    BodyScale * MyLanguage.Instance.LanguageTextScale
                )
                .Y;

        internal SelectableMessage(
            ChatEntry entry,
            float width,
            Action focus,
            string query,
            string prefix,
            Color authorColor,
            float lineHeight,
            bool showTextShadow = false,
            float firstLineInset = 0f
        )
            : base(
                size: Units(width, 40),
                font: "Blue",
                textScale: BodyScale,
                textBoxAlign: TopLeft,
                drawScrollbarH: false,
                drawScrollbarV: false,
                selectable: true,
                showTextShadow: showTextShadow
            )
        {
            Entry = entry;
            this.focus = focus;
            this.lineHeight = lineHeight;
            Name = "BetterChatMessage";
            CanHaveFocus = true;
            m_text.Append(prefix).Append(entry.Text);
            if (firstLineInset > 0f)
                WrapFlushLeft(firstLineInset);
            else
                WrapCompact(prefix.Length != 0);

            Size = new Vector2(Size.X, lines.Count * lineHeight);
            BuildTextRuns(prefix.Length, authorColor, query);
            tops.Add(0f);
            // GetLines returns the label's whole line pool, used or not.
            foreach (
                var line in ((IEnumerable)RichLines.Invoke(m_label, null))
                    .Cast<object>()
                    .Take(lines.Count)
            )
                tops.Add(
                    tops[tops.Count - 1]
                        + Math.Max(lineHeight, ((Vector2)RichLineSize.GetValue(line)).Y)
                );
            if (tops[tops.Count - 1] > Size.Y)
            {
                // A new size refreshes the label from the plain text: build the runs again.
                Size = new Vector2(Size.X, tops[tops.Count - 1]);
                BuildTextRuns(prefix.Length, authorColor, query);
            }
        }

        private void WrapCompact(bool hasAuthor)
        {
            m_label.Append(m_text, Font, TextScaleWithLanguage, Vector4.One);
            ReadWrappedLines(0, 0);
            if (hasAuthor && lines.Count > 1)
            {
                // Like Discord compact, continuation lines use a fixed hanging
                // indent just past the author column. Let Keen wrap both widths.
                var start = lines[1].Start;
                var indent = CompactContinuation * X;
                lines.RemoveRange(1, lines.Count - 1);
                m_label.MaxLineWidth -= indent;
                m_label.Clear();
                m_label.Append(
                    m_text.ToString(start, m_text.Length - start),
                    Font,
                    TextScaleWithLanguage,
                    Vector4.One
                );
                ReadWrappedLines(start, indent);
            }
        }

        private void WrapFlushLeft(float firstLineInset)
        {
            var text = m_text.ToString();
            var indent = firstLineInset;
            var start = 0;
            do
            {
                var newline = text.IndexOf('\n', start);
                var paragraphEnd = newline < 0 ? text.Length : newline;
                if (paragraphEnd > start && text[paragraphEnd - 1] == '\r')
                    paragraphEnd--;
                do
                {
                    // Measure the original text so runs of spaces and explicit
                    // newlines keep their offsets when drawn and selected.
                    var length = paragraphEnd - start;
                    var fit = ComputeCharsThatFit(
                        Font,
                        new StringBuilder(text, start, length, length),
                        TextScaleWithLanguage,
                        m_label.MaxLineWidth - indent
                    );
                    var end = start + Math.Min(length, Math.Max(1, fit));
                    if (end < paragraphEnd)
                    {
                        var space = text.LastIndexOf(' ', end - 1, end - start);
                        if (space >= start && !text.AsSpan(start, space - start).IsWhiteSpace())
                            end = space + 1;
                        else if (char.IsLowSurrogate(text[end]))
                            end = end - 1 > start ? end - 1 : end + 1;
                    }
                    lines.Add((start, end, indent));
                    indent = 0f;
                    start = end;
                } while (start < paragraphEnd);
                if (newline < 0)
                    break;
                start = newline + 1;
            } while (start <= text.Length);
        }

        // Keen's read-only text control draws rich-label wraps but maps its
        // caret and selection to explicit newlines. Keep both visual breaks and
        // original character offsets, including CRLF, for selection and copy.
        private void ReadWrappedLines(int start, float indent)
        {
            foreach (
                var line in ((IEnumerable)RichLines.Invoke(m_label, null))
                    .Cast<object>()
                    .Take(NumberOfRows)
            )
            {
                var displayed = (string)RichLineText.GetValue(line);
                var end = Math.Min(m_text.Length, start + displayed.Length);
                lines.Add((start, end, indent));
                start = end;
                if (start + 1 < m_text.Length && m_text[start] == '\r' && m_text[start + 1] == '\n')
                    start++;
                if (start < m_text.Length && m_text[start] == '\n')
                    start++;
            }
        }

        private void BuildTextRuns(int authorLength, Color authorColor, string query)
        {
            var runs = new List<(int Start, int End, string Font, Vector4 Color)>();
            if (authorLength != 0)
                runs.Add((0, authorLength, "White", authorColor.ToVector4()));
            var position = authorLength;
            foreach (var match in SearchHighlights(Entry.Text, query))
            {
                runs.Add((position, authorLength + match.Start, Font, Vector4.One));
                position = authorLength + match.End;
                runs.Add(
                    (authorLength + match.Start, position, "White", MyGuiConstants.LABEL_TEXT_COLOR)
                );
            }
            runs.Add((position, m_text.Length, Font, Vector4.One));

            // Wrap once with the native font metrics. Build coloured native
            // runs on those same lines without inserting spaces into m_text.
            m_label.MaxLineWidth = float.MaxValue;
            m_label.Clear();
            m_label.CharactersDisplayed = -1;
            var spaceWidth = MyGuiManager
                .MeasureString(Font, new StringBuilder(" "), TextScaleWithLanguage)
                .X;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (i != 0)
                    m_label.AppendLine();
                if (line.Indent > 0)
                {
                    // Keep the spacer at or below the body scale. Enlarging a
                    // short spacer also enlarges the native line height.
                    var spacer = new StringBuilder().Append(
                        ' ',
                        (int)Math.Ceiling(line.Indent / spaceWidth)
                    );
                    var spacerWidth = MyGuiManager
                        .MeasureString(Font, spacer, TextScaleWithLanguage)
                        .X;
                    m_label.Append(
                        spacer,
                        Font,
                        TextScaleWithLanguage * Math.Min(1f, line.Indent / spacerWidth),
                        Vector4.Zero
                    );
                }
                foreach (var run in runs)
                {
                    var start = Math.Max(line.Start, run.Start);
                    var end = Math.Min(line.End, run.End);
                    if (end > start)
                        m_label.Append(
                            m_text.ToString(start, end - start),
                            run.Font,
                            TextScaleWithLanguage,
                            run.Color
                        );
                }
            }
        }

        private float Measure(int start, int end) =>
            end <= start
                ? 0f
                : MyGuiManager
                    .MeasureString(
                        Font,
                        new StringBuilder(m_text.ToString(start, end - start)),
                        TextScaleWithLanguage
                    )
                    .X;

        protected override Vector2 GetCarriageOffset(int index)
        {
            if (lines == null || lines.Count == 0)
                return base.GetCarriageOffset(index);

            var row = lines.FindLastIndex(line => line.Start <= index);
            var line = lines[row];
            return new Vector2(
                line.Indent + Measure(line.Start, Math.Min(index, line.End)),
                tops[row]
            );
        }

        protected override int GetCarriagePositionFromMouseCursor()
        {
            var mouse = MyGuiManager.MouseCursorPosition - GetPositionAbsoluteTopLeft();
            var row = Math.Max(0, tops.FindLastIndex(top => top <= mouse.Y));
            row = Math.Min(row, lines.Count - 1);
            var line = lines[row];
            var index = line.Start;
            while (index < line.End)
            {
                var left = Measure(line.Start, index);
                var right = Measure(line.Start, index + 1);
                if (mouse.X < line.Indent + (left + right) / 2f)
                    break;
                index++;
            }
            return index;
        }

        protected override void DrawSelectionBackgrounds(MyRectangle2D area, float transitionAlpha)
        {
            if (m_selection.Length == 0)
                return;

            var selectionEnd = m_selection.Start + m_selection.Length;
            var color = ApplyColorMaskModifiers(SelectionColor, Enabled, transitionAlpha);
            for (var row = 0; row < lines.Count; row++)
            {
                var line = lines[row];
                var start = Math.Max(line.Start, m_selection.Start);
                var end = Math.Min(line.End, selectionEnd);
                if (start >= end)
                    continue;

                var left = Measure(line.Start, start);
                MyGuiManager.DrawSpriteBatch(
                    BlankTexture,
                    area.LeftTop + new Vector2(line.Indent + left, tops[row]),
                    new Vector2(Measure(line.Start, end) - left, tops[row + 1] - tops[row]),
                    color,
                    TopLeft
                );
            }
        }

        public override void Draw(float transitionAlpha, float backgroundTransitionAlpha)
        {
            // The base multiline Draw applies a single colour to every rich
            // run. Use its native label and selection with independent colours.
            var area = new MyRectangle2D(GetPositionAbsoluteTopLeft(), Size);
            var clip = new RectangleF(area.LeftTop, area.Size);
            using (MyGuiManager.UsingScissorRectangle(ref clip))
            {
                DrawSelectionBackgrounds(area, transitionAlpha);
                m_label.Position = area.LeftTop;
                m_label.Draw(transitionAlpha, backgroundTransitionAlpha);
                if (HasFocus && caretFrame++ % 60 < 45)
                {
                    MyGuiManager.DrawSpriteBatch(
                        BlankTexture,
                        area.LeftTop + GetCarriageOffset(CarriagePositionIndex),
                        1,
                        lineHeight,
                        ApplyColorMaskModifiers(Vector4.One, Enabled, transitionAlpha),
                        TopLeft
                    );
                }
            }
        }

        public override MyGuiControlBase HandleInput()
        {
            if (
                HasFocus
                && MyInput.Static.IsAnyCtrlKeyPressed()
                && MyInput.Static.IsNewKeyPressed(MyKeys.C)
            )
            {
                if (m_selection.Length == 0)
                    Copy(Entry);
                else
                    MyVRage.Platform.System.Clipboard = m_text.ToString(
                        m_selection.Start,
                        m_selection.Length
                    );
                return this;
            }

            var handled = base.HandleInput();
            if (HasFocus && MyInput.Static.IsNewLeftMouseReleased() && m_selection.Length == 0)
                focus();
            return handled;
        }
    }
}

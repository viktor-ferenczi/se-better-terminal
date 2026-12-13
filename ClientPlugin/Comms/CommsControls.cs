using System;
using System.Linq;
using System.Text;
using Sandbox.Game.Screens.Helpers;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using VRageRender;

namespace ClientPlugin.Comms;

// Coordinates use the Terminal page's safe-area space, with design units shared
// by the scrollable areas and their contents.
internal sealed class CommsSurface : MyGuiControlParent
{
    internal const float X = 0.000848f;
    internal const float Y = 0.001111f;
    internal static readonly MyGuiDrawAlignEnum TopLeft =
        MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;

    internal CommsSurface(float width, float height, MyGuiCompositeTexture background = null)
        : base(size: Units(width, height))
    {
        BackgroundTexture = background;
    }

    internal static Vector2 Units(float x, float y) => new Vector2(x * X, y * Y);

    internal T Put<T>(T control, float x, float y)
        where T : MyGuiControlBase
    {
        control.Position = Units(x, y) - Size / 2f;
        control.OriginAlign = TopLeft;
        Controls.Add(control);
        return control;
    }

    internal CommsSurface Block(
        float x,
        float y,
        float width,
        float height,
        MyGuiCompositeTexture background = null
    ) => Put(new CommsSurface(width, height, background), x, y);

    internal MyGuiControlLabel Label(
        string text,
        float x,
        float y,
        float width,
        float scale = 0.70f,
        string font = "Blue"
    )
    {
        return Put(
            new MyGuiControlLabel(
                text: text,
                textScale: scale,
                font: font,
                isAutoEllipsisEnabled: true,
                maxWidth: Units(width, 0).X
            ),
            x,
            y
        );
    }

    internal void Heading(string text, float x, float y, float width)
    {
        Block(x, y, width, 31, MyGuiConstants.TEXTURE_RECTANGLE_DARK_BORDER)
            .Label(text, 12, 5, width - 24);
    }

    internal void Divide(float x, float top, float bottom)
    {
        var line = Put(new MyGuiControlSeparatorList { Size = Size }, 0, 0);
        line.AddVertical(Units(x, top) - Size / 2, (bottom - top) * Y, 0.002f);
    }

    internal MyGuiControlCheckbox Check(
        string name,
        float x,
        float y,
        bool value,
        Action<bool> changed
    )
    {
        var checkbox = Put(new MyGuiControlCheckbox(isChecked: value) { Name = name }, x, y);
        checkbox.IsCheckedChanged += control => changed(control.IsChecked);
        return checkbox;
    }

    internal MyGuiControlCombobox Combo(
        string name,
        float x,
        float y,
        float width,
        long selected,
        Action<long> changed,
        params string[] choices
    )
    {
        var box = Put(
            new MyGuiControlCombobox(
                size: Units(width, 35),
                openAreaItemsCount: choices.Length,
                isAutoscaleEnabled: true,
                isAutoEllipsisEnabled: true,
                minTextScale: 0.52f
            )
            {
                Name = name,
            },
            x,
            y
        );
        for (var index = 0; index < choices.Length; index++)
            box.AddItem(index, choices[index], index, sort: false);
        box.SelectItemByKey(selected, false);
        box.ItemSelected += () => changed(box.GetSelectedKey());
        return box;
    }

    internal MyGuiControlListbox List(
        string name,
        float x,
        float y,
        float width,
        int rows,
        bool compact = false,
        bool scroll = false
    )
    {
        var list = new MyGuiControlListbox
        {
            Name = name,
            VisualStyle = MyGuiControlListboxStyleEnum.ChatScreen,
            VisibleRowsCount = rows,
            Size = Units(width, 0),
            MultiSelect = false,
        };
        if (compact)
        {
            var native = MyGuiControlListbox.GetVisualStyle(
                MyGuiControlListboxStyleEnum.ChatScreen
            );
            var style = native.CloneShallow();
            var scrollbar = scroll
                ? MyGuiConstants.COMBOBOX_VSCROLLBAR_SIZE.X + native.ScrollbarMargin.HorizontalSum
                : 0;
            style.ItemSize = new Vector2(
                width * X - native.TextOffset - scrollbar,
                native.ItemSize.Y
            );
            style.DrawScroll = scroll;
            style.ItemTextureFocus = native.ItemTextureFocus;
            style.ItemTextureActive = native.ItemTextureActive;
            style.TextColorFocus = native.TextColorFocus;
            style.TextColorHighlight = native.TextColorHighlight;
            list.ApplyStyle(style);
        }
        return Put(list, x, y);
    }

    internal MyGuiControlButton Button(
        string text,
        float x,
        float y,
        float width,
        float height,
        Action action,
        bool selected = false,
        float scale = 0.62f
    )
    {
        return Put(
            new MyGuiControlButton(
                visualStyle: MyGuiControlButtonStyleEnum.Rectangular,
                size: Units(width, height),
                text: new StringBuilder(text),
                textScale: scale,
                onButtonClick: _ => action(),
                activateOnMouseRelease: true,
                isAutoscaleEnabled: true,
                isEllipsisEnabled: true
            )
            {
                Name = text,
                Checked = selected,
            },
            x,
            y
        );
    }

    internal MyGuiControlSearchBox Search(
        string text,
        float x,
        float y,
        float width,
        float height,
        string name,
        string placeholder,
        Action<string> changed
    )
    {
        var box = new MyGuiControlSearchBox(size: Units(width, height)) { Name = name };
        var label = box.Controls.OfType<MyGuiControlLabel>().First();
        label.Text = placeholder;
        label.Font = "Blue";
        var clear = (MyGuiControlButton)box.Controls.GetControlByName("SearchBoxClear");
        clear.Name = name + "Clear";
        clear.SetToolTip("Clear search");
        box.TextBox.Name = name + "Text";
        box.TextBox.SetToolTip(placeholder);
        box.SearchText = text;
        clear.Visible = text.Length != 0;
        box.OnTextChanged += value =>
        {
            clear.Visible = value.Length != 0;
            changed(value);
        };
        return Put(box, x, y);
    }

    internal void SetHeight(float height)
    {
        var newHeight = Units(0, height).Y;
        var shift = new Vector2(0, (Size.Y - newHeight) / 2f);
        foreach (var control in Controls)
            control.Position += shift;
        Size = new Vector2(Size.X, newHeight);
    }

    internal MyGuiControlScrollablePanel Scroll(
        CommsSurface content,
        float x,
        float y,
        float width,
        float height
    )
    {
        var panel = new MyGuiControlScrollablePanel(content)
        {
            Size = Units(width, height),
            ScrollbarVEnabled = true,
        };
        return Put(panel, x, y);
    }
}

// Keep the control and drawing anchor at the requested optical center.
internal sealed class InkCenteredLabel : MyGuiControlLabel
{
    private static readonly MyGuiDrawAlignEnum Center =
        MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER;
    private readonly RectangleF ink;
    private readonly MyGuiControlBase alignmentSource;

    internal InkCenteredLabel(
        string text,
        float scale,
        Color color,
        float maxWidth,
        MyGuiControlBase alignmentSource
    )
        : base(
            text: text,
            textScale: scale,
            font: "White",
            colorMask: color.ToVector4(),
            originAlign: Center
        )
    {
        DrawAlign = Center;
        this.alignmentSource = alignmentSource;
        ink = ChatArt.MeasureGlyphs(text, Font, TextScaleWithLanguage);
        var width = MyGuiManager.GetNormalizedSizeFromScreenSize(ink.Size).X;
        if (width > maxWidth)
        {
            TextScale *= maxWidth / width;
            ink = ChatArt.MeasureGlyphs(text, Font, TextScaleWithLanguage);
        }
        Size = MyGuiManager.GetNormalizedSizeFromScreenSize(ink.Size);
    }

    internal void PutAt(CommsSurface parent, float x, float y)
    {
        parent.Put(this, x, y);
        OriginAlign = Center;
    }

    public override void Draw(float transitionAlpha, float backgroundTransitionAlpha)
    {
        var center = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(
            GetPositionAbsolute()
        );
        var source = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(
            alignmentSource.GetPositionAbsoluteTopLeft()
        );
        if (alignmentSource is MyGuiControlImage)
        {
            // Keen's image control truncates the sprite position and extent.
            var size = MyGuiManager.GetScreenSizeFromNormalizedSize(alignmentSource.Size);
            center = new Vector2(
                (int)source.X + (int)size.X / 2f,
                (int)source.Y + (int)size.Y / 2f
            );
        }
        else
        {
            // The first rich text line uses Keen's rounded text origin.
            center.Y += (float)Math.Ceiling(source.Y) - source.Y;
        }
        var color = ApplyColorMaskModifiers(ColorMask, Enabled, transitionAlpha);
        MyRenderProxy.DrawString(
            (int)MyStringHash.GetOrCompute(Font),
            center - ink.Center,
            color,
            Text,
            TextScaleWithLanguage * MyGuiManager.GetSafeScreenScale(),
            float.PositiveInfinity,
            false
        );
    }
}

// Keep Keen's multiline editing and clipboard handling, with the stock
// Terminal textbox textures and foreground opacity.
internal sealed class CommsDraft : MyGuiControlMultilineEditableText
{
    private readonly float? hudBackgroundOpacity;

    private readonly ChatInputHistory history;
    private bool recalling;

    internal CommsDraft(
        Vector2 size,
        string text,
        ChatInputHistory history,
        float? hudBackgroundOpacity = null
    )
        : base(
            size: size,
            font: "Blue",
            textScale: 0.8f,
            contents: hudBackgroundOpacity.HasValue ? null : new StringBuilder(text),
            drawScrollbarV: false,
            drawScrollbarH: false,
            textBoxAlign: CommsSurface.TopLeft,
            textPadding: new MyGuiBorderThickness(
                left: 0.008f,
                right: 0.008f,
                top: 0.007f,
                bottom: 0.004f
            )
        )
    {
        this.history = history;
        history.Edited();
        TextChanged += _ =>
        {
            if (!recalling)
                history.Edited();
        };
        this.hudBackgroundOpacity = hudBackgroundOpacity;
        Name = "BetterChatDraft";
        TextWrap = true;
        ForceUseOfUiOpacityForBackground = true;
        SetToolTip("Type a message");
        if (hudBackgroundOpacity.HasValue)
        {
            var inset = Math.Max(0f, (size.Y - GetCarriageHeight()) / 2f);
            TextPadding = new MyGuiBorderThickness(0.008f, 0.008f, inset, inset);
            Text = new StringBuilder(text);
        }
    }

    protected override void DrawBackground(float transitionAlpha) =>
        base.DrawBackground(transitionAlpha * (hudBackgroundOpacity ?? 1f));

    // In a multiline draft, Up and Down move between lines before recalling history.
    internal bool RecallSent()
    {
        var input = MyInput.Static;
        if (
            !HasFocus
            || IsImeActive
            || input.IsAnyCtrlKeyPressed()
            || input.IsAnyShiftKeyPressed()
            || input.IsAnyAltKeyPressed()
        )
            return false;
        var older = input.IsNewKeyPressed(MyKeys.Up);
        if (!older && !input.IsNewKeyPressed(MyKeys.Down))
            return false;

        var text = Text.ToString();
        var caret = Math.Min(CarriagePositionIndex, text.Length);
        if ((older ? text.Substring(0, caret) : text.Substring(caret)).IndexOf('\n') >= 0)
            return false;
        var recalled = older ? history.Older(text) : history.Newer();
        if (recalled == null)
            return false;

        recalling = true;
        Text = new StringBuilder(recalled);
        CarriagePositionIndex = recalled.Length;
        recalling = false;
        return true;
    }

    private static class HudTextbox
    {
        private static readonly MyGuiControlTextbox.StyleDefinition Style =
            MyGuiControlTextbox.GetVisualStyle(MyGuiControlTextboxStyleEnum.Default);
        internal static readonly MyGuiCompositeTexture Normal = Stretch(Style.NormalTexture);
        internal static readonly MyGuiCompositeTexture Highlight = Stretch(Style.HighlightTexture);
        internal static readonly MyGuiCompositeTexture Focus = Stretch(
            Style.FocusTexture ?? Style.HighlightTexture
        );

        // Use Keen's one-row HUD skin on the editable text control.
        private static MyGuiCompositeTexture Stretch(MyGuiCompositeTexture texture) =>
            new()
            {
                LeftCenter = texture.LeftTop,
                Center = texture.CenterTop,
                RightCenter = texture.RightTop,
            };
    }

    public override void Draw(float transitionAlpha, float backgroundTransitionAlpha)
    {
        if (hudBackgroundOpacity.HasValue)
        {
            // Keep the caret's complete visual line in the one-row viewport.
            SetScrollbarValueV = ScrollbarValueV + GetCarriageOffset(CarriagePositionIndex).Y;
            BackgroundTexture =
                HasHighlight ? HudTextbox.Highlight
                : HasFocus ? HudTextbox.Focus
                : HudTextbox.Normal;
        }
        else
        {
            BackgroundTexture = HasHighlight
                ? MyGuiConstants.TEXTURE_TEXTBOX_HIGHLIGHT
                : MyGuiConstants.TEXTURE_TEXTBOX;
        }
        base.Draw(transitionAlpha, backgroundTransitionAlpha);
    }
}

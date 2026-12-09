using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using ClientPlugin.Settings.Tools;
using Sandbox.Graphics.GUI;
using Sandbox.Graphics.Gui;
using VRage.Game;
using VRageMath;

namespace ClientPlugin.Settings.Elements;

internal class ColorAttribute : Attribute, IElement
{
    private const float TextBoxWidth = 0.1f;
    private const float ResetWidth = 0.075f;

    public readonly bool HasAlpha;
    public readonly string Label;
    public readonly string Description;

    private Color originalBorderColor;

    public ColorAttribute(bool hasAlpha = false, string label = null, string description = null)
    {
        HasAlpha = hasAlpha;
        Label = label;
        Description = description;
    }

    public List<Control> GetControls(
        string name,
        Func<object> propertyGetter,
        Action<object> propertySetter
    )
    {
        var initialColor = (Color)propertyGetter();
        var defaultColor = DefaultColor(name);
        var initialColorHex = HasAlpha
            ? initialColor.ToHexStringRgba()
            : initialColor.ToHexStringRgb();

        var sample = new MyGuiControlButton(visualStyle: MyGuiControlButtonStyleEnum.SquareSmall)
        {
            CanHaveFocus = true,
            BorderColor = initialColor,
            BorderEnabled = true,
            BorderSize = 20,
        };
        sample.SetToolTip("Click to open the color picker.");

        var textBox = new MyGuiControlTextbox(
            defaultText: initialColorHex,
            maxLength: HasAlpha ? 8 : 6
        )
        {
            Size = new Vector2(TextBoxWidth, 0.04f),
        };

        var reset = new MyGuiControlButton(
            visualStyle: MyGuiControlButtonStyleEnum.Rectangular,
            size: new Vector2(ResetWidth, 0.035f),
            text: new StringBuilder("Default"),
            textScale: 0.6f,
            onButtonClick: _ => ApplyColor(defaultColor),
            activateOnMouseRelease: true,
            isAutoscaleEnabled: true,
            isEllipsisEnabled: true
        )
        {
            Name = name + "Default",
        };
        reset.SetToolTip("Use the default color.");
        var resetPadding = MyGuiControlButton
            .GetVisualStyle(MyGuiControlButtonStyleEnum.Rectangular)
            .Padding;
        // The text box's drawn background is clamped up to the texture minimum
        // and anchored at the top, so its visible centre sits below the
        // control's centre. The button's texture is drawn above its own centre
        // by half the style padding. Offset the button by both amounts so its
        // visible centre matches the hex box instead of sitting above it.
        var textStyle = MyGuiControlTextbox.GetVisualStyle(
            MyGuiControlTextboxStyleEnum.Default
        );
        var resetOffsetY =
            Math.Max(0f, textStyle.NormalTexture.MinSizeGui.Y - textBox.Size.Y) / 2f
            + resetPadding.Top / 2f;

        originalBorderColor = textBox.BorderColor;

        void ApplyColor(Color color)
        {
            sample.BorderColor = color;
            var text = HasAlpha ? color.ToHexStringRgba() : color.ToHexStringRgb();
            if (text != textBox.Text)
                textBox.Text = text;
            if (color != PropertyGetter())
                PropertySetter(color);
        }

        void OpenColorPicker()
        {
            var dialog = new MyGuiScreenDialogColor(MyCommonTexts.DialogAmount_SetValueCaption);
            // The dialog exposes no public setter for its color, so read the
            // private picker field. If a game update renames m_color this
            // lookup returns null: the dialog still opens and applies the
            // confirmed color, only the initial color is left at its default.
            // Check MyGuiScreenDialogColor in the game code when that happens.
            var field = typeof(MyGuiScreenDialogColor).GetField(
                "m_color",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            if (field?.GetValue(dialog) is MyGuiControlColor control)
                control.SetColor(PropertyGetter());
            dialog.OnConfirmed += (r, g, b) => ApplyColor(new Color(r, g, b));
            MyGuiSandbox.AddScreen(dialog);
        }

        sample.ButtonClicked += _ => OpenColorPicker();

        textBox.TextChanged += box =>
        {
            if (
                HasAlpha
                    ? box.Text.TryParseColorFromHexRgba(out var color)
                    : box.Text.TryParseColorFromHexRgb(out color)
            )
            {
                box.BorderColor = originalBorderColor;
                box.BorderEnabled = false;

                sample.BorderColor = color;

                if (color != PropertyGetter())
                    PropertySetter(color);

                var text = HasAlpha ? color.ToHexStringRgba() : color.ToHexStringRgb();
                if (text != box.Text)
                    box.Text = text;
            }
            else
            {
                box.BorderColor = Color.Red;
                box.BorderEnabled = true;
            }
        };

        textBox.SetToolTip(Description);

        var label = Tools.Tools.GetLabelOrDefault(name, Label);
        return new List<Control>()
        {
            new Control(new MyGuiControlLabel(text: label), minWidth: Control.LabelMinWidth),
            // The swatch is a button as well, so nudge it onto the hex box's
            // optical centre the same way as the Default button.
            new Control(sample, offset: new Vector2(0f, 0.005f)),
            // The gap separates the Default button from the hex box; the hex
            // box is a fixed width so every row's button lines up.
            new Control(textBox, fixedWidth: TextBoxWidth, rightMargin: 0.006f),
            new Control(
                reset,
                fixedWidth: ResetWidth,
                offset: new Vector2(resetPadding.Left / 2f, resetOffsetY)
            ),
        };

        void PropertySetter(Color color) => propertySetter(color);
        Color PropertyGetter() => (Color)propertyGetter();
    }

    // The value the property has in an unmodified config, for the reset button.
    private static Color DefaultColor(string name)
    {
        var property = typeof(Config).GetProperty(name);
        return property?.GetValue(Config.Default) is Color color ? color : Color.Black;
    }

    public List<Type> SupportedTypes { get; } = new List<Type>() { typeof(Color) };
}

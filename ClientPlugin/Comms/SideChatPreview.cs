using System;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Comms;

// Small live sample of the Side Chat window in the settings dialog.
internal sealed class SideChatPreview : MyGuiControlBase
{
    private static readonly MyGuiDrawAlignEnum TopLeft =
        MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;

    internal SideChatPreview(Vector2 position, Vector2 size)
        : base(position: position, size: size, isActiveControl: false)
    {
        Name = "BetterChatPreview";
    }

    // The settings dialog positions it; these are its closed-state defaults.
    internal static SideChatPreview Create() =>
        new(new Vector2(0.35f, -0.04f), new Vector2(0.18f, 0.20f));

    public override void Draw(float transitionAlpha, float backgroundTransitionAlpha)
    {
        if (!Visible)
            return;

        var topLeft = GetPositionAbsoluteTopLeft();
        SideChatWindow.Draw(topLeft, Size, transitionAlpha);

        var text = new Color(225, 236, 242) * transitionAlpha;
        var muted = new Color(154, 182, 197) * transitionAlpha;
        var scale = 0.44f;
        var width = Size.X - 0.030f;
        MyGuiManager.DrawString(
            "White",
            "Global   Faction   Nearby",
            topLeft + new Vector2(0.009f, 0.018f),
            scale,
            text,
            TopLeft,
            useFullClientArea: false,
            maxTextWidth: width
        );

        var lines = new[]
        {
            "Engineer: Hello there",
            "Pilot: Ready to go",
            "Engineer: Docking now",
            "Pilot: Copy that",
            "Engineer: Cargo full",
        };
        var y = 0.050f;
        foreach (var line in lines)
        {
            MyGuiManager.DrawString(
                "Blue",
                line,
                topLeft + new Vector2(0.009f, y),
                scale,
                line == lines[0] ? text : muted,
                TopLeft,
                useFullClientArea: false,
                maxTextWidth: width
            );
            y += 0.020f;
        }

        var barColor = Config.Current.SideChatScrollbarColor;
        var barX = topLeft.X + Size.X - 0.008f;
        var barTop = topLeft.Y + 0.050f;
        var barHeight = Size.Y - 0.080f;
        MyGuiManager.DrawRectangle(
            new Vector2(barX, barTop),
            new Vector2(0.003f, barHeight),
            new Color(20, 30, 36, (int)Math.Round(120f * transitionAlpha))
        );
        var thumbHeight = barHeight * 0.42f;
        MyGuiManager.DrawRectangle(
            new Vector2(barX, barTop + (barHeight - thumbHeight) * 0.5f),
            new Vector2(0.003f, thumbHeight),
            new Color(
                barColor.R,
                barColor.G,
                barColor.B,
                (int)Math.Round(220f * transitionAlpha)
            )
        );

        MyGuiManager.DrawString(
            "White",
            "Send to Global",
            topLeft + new Vector2(0.009f, Size.Y - 0.050f),
            scale,
            muted,
            TopLeft,
            useFullClientArea: false,
            maxTextWidth: width
        );
        MyGuiManager.DrawRectangle(
            topLeft + new Vector2(0.009f, Size.Y - 0.030f),
            new Vector2(Size.X - 0.018f, 0.022f),
            new Color(30, 42, 50, (int)Math.Round(160f * transitionAlpha))
        );
    }
}

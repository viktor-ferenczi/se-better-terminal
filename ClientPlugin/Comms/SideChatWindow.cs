using System;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRageMath;

namespace ClientPlugin.Comms;

// Shared drawing of the Side Chat window, so the settings dialog can preview it.
internal static class SideChatWindow
{
    private const string BlankTexture = @"Textures\GUI\Blank.dds";

    internal static void Draw(Vector2 topLeft, Vector2 size, float alpha)
    {
        if (alpha <= 0f)
            return;

        var opacity = Config.Current.SideChatWindowOpacity / 100f;
        var fillAlpha = (int)Math.Round(255f * opacity * alpha);
        if (fillAlpha <= 0)
            return;

        var background = Config.Current.SideChatBackgroundColor;
        var fill = new Color(background.R, background.G, background.B, fillAlpha);
        var border = Config.Current.SideChatBorderColor;
        var borderAlpha = Config.Current.SideChatBorder
            ? (int)Math.Round(255f * opacity * alpha)
            : 0;
        var borderInk = new Color(border.R, border.G, border.B, borderAlpha);

        if (Config.Current.SideChatRounded)
        {
            DrawRounded(topLeft, size, fill, borderInk, borderAlpha);
            return;
        }

        MyGuiManager.DrawRectangle(topLeft, size, fill);
        if (borderAlpha > 0)
            MyGuiManager.DrawBorders(topLeft, size, borderInk, 1);
    }

    private static void DrawRounded(
        Vector2 topLeft,
        Vector2 size,
        Color fill,
        Color border,
        int borderAlpha
    )
    {
        var origin = new Vector2I(
            MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(topLeft)
        );
        var pixels = new Vector2I(MyGuiManager.GetScreenSizeFromNormalizedSize(size));
        var radius = Math.Min(
            ChatArt.RoundedCornerRadius,
            Math.Min(pixels.X, pixels.Y) / 2
        );
        if (radius < 2)
        {
            MyGuiManager.DrawRectangle(topLeft, size, fill);
            if (borderAlpha > 0)
                MyGuiManager.DrawBorders(topLeft, size, border, 1);
            return;
        }

        void Fill(int x, int y, int width, int height, Color color) =>
            MyGuiManager.DrawSpriteBatch(
                BlankTexture,
                new Rectangle(origin.X + x, origin.Y + y, width, height),
                color,
                ignoreBounds: false,
                waitTillLoaded: true
            );

        void Corner(bool borderCorner, int index, int x, int y, Color color) =>
            MyGuiManager.DrawSpriteBatch(
                ChatArt.RoundedCorner(borderCorner, index),
                new Rectangle(x, y, radius, radius),
                color,
                ignoreBounds: false,
                waitTillLoaded: true
            );

        var right = pixels.X - radius;
        var bottom = pixels.Y - radius;
        Fill(radius, 0, pixels.X - 2 * radius, radius, fill);
        Fill(radius, bottom, pixels.X - 2 * radius, radius, fill);
        Fill(0, radius, radius, pixels.Y - 2 * radius, fill);
        Fill(right, radius, radius, pixels.Y - 2 * radius, fill);
        Fill(radius, radius, pixels.X - 2 * radius, pixels.Y - 2 * radius, fill);
        Corner(false, 0, origin.X, origin.Y, fill);
        Corner(false, 1, origin.X + right, origin.Y, fill);
        Corner(false, 2, origin.X, origin.Y + bottom, fill);
        Corner(false, 3, origin.X + right, origin.Y + bottom, fill);

        if (borderAlpha <= 0)
            return;

        Fill(radius, 0, pixels.X - 2 * radius, 1, border);
        Fill(radius, pixels.Y - 1, pixels.X - 2 * radius, 1, border);
        Fill(0, radius, 1, pixels.Y - 2 * radius, border);
        Fill(pixels.X - 1, radius, 1, pixels.Y - 2 * radius, border);
        Corner(true, 0, origin.X, origin.Y, border);
        Corner(true, 1, origin.X + right, origin.Y, border);
        Corner(true, 2, origin.X, origin.Y + bottom, border);
        Corner(true, 3, origin.X + right, origin.Y + bottom, border);
    }
}

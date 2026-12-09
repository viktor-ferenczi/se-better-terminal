using System;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;
using VRageRender;
using VRageRender.Messages;

namespace ClientPlugin.Comms;

internal static class ChatArt
{
    internal const int InitialsAvatarSize = 64;
    internal static readonly Color InitialsColor = new Color(228, 246, 253);
    private static readonly Color AvatarOutline = new Color(83, 107, 122);
    private static readonly Color ImageBackdrop = new Color(32, 42, 48);
    private const float Radius = 6;
    private const float Outline = 1.6f;
    private const int PlaneSize = 48;
    private static string planeTexture;
    private static string dotTexture;
    private static string dotSpacerTexture;
    private static readonly string[] fillCorners = new string[4];
    private static readonly string[] borderCorners = new string[4];

    internal const int RoundedCornerRadius = 10;

    // Both the generated fallback and Steam RGBA pass through this mask.
    // Keep the outline inside the same rounded shape as the image.
    internal static byte[] RoundedAvatar(Color background, int size, byte[] steamRgba = null)
    {
        var pixels = steamRgba ?? new byte[size * size * 4];
        var scale = (float)size / InitialsAvatarSize;
        var radius = Radius * scale;
        var outline = Outline * scale;
        var center = size / 2f;
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var offset = (y * size + x) * 4;
            var fromCenter = new Vector2(Math.Abs(x + 0.5f - center), Math.Abs(y + 0.5f - center));
            var edge = fromCenter - new Vector2(center - radius);
            var distance =
                Vector2.Max(edge, Vector2.Zero).Length()
                + Math.Min(Math.Max(edge.X, edge.Y), 0)
                - radius;
            var outer = MathHelper.Clamp(0.5f - distance, 0, 1);
            if (outer == 0)
            {
                WritePixel(pixels, offset, Color.Transparent, 0);
                continue;
            }

            var inner = MathHelper.Clamp(0.5f - (distance + outline), 0, outer);
            var color = background;
            if (steamRgba != null)
            {
                var image = new Color(pixels[offset], pixels[offset + 1], pixels[offset + 2]);
                color = Color.Lerp(ImageBackdrop, image, pixels[offset + 3] / 255f);
            }
            WritePixel(pixels, offset, Color.Lerp(AvatarOutline, color, inner / outer), outer);
        }
        return pixels;
    }

    internal static MyGuiHighlightTexture SendIcon()
    {
        if (planeTexture == null)
        {
            // A generic paper plane with a fold cut between its two wings.
            var path = new[]
            {
                new Vector2(4, 23),
                new Vector2(44, 8),
                new Vector2(34, 46),
                new Vector2(22, 34),
                new Vector2(14, 41),
                new Vector2(16, 29),
                new Vector2(35, 16),
                new Vector2(14, 27),
            };
            var pixels = new byte[PlaneSize * PlaneSize * 4];
            for (var y = 0; y < PlaneSize; y++)
            for (var x = 0; x < PlaneSize; x++)
            {
                var covered = 0;
                for (var sy = 0; sy < 4; sy++)
                for (var sx = 0; sx < 4; sx++)
                    if (ContainsPoint(path, x + (sx + 0.5f) / 4, y + (sy + 0.5f) / 4))
                        covered++;
                if (covered > 0)
                    WritePixel(pixels, (y * PlaneSize + x) * 4, InitialsColor, covered / 16f);
            }

            planeTexture = "BetterChatSend-" + Guid.NewGuid().ToString("N");
            MyRenderProxy.CreateGeneratedTexture(
                planeTexture,
                PlaneSize,
                PlaneSize,
                MyGeneratedTextureType.RGBA,
                data: pixels,
                generateMipmaps: false
            );
        }

        // The render thread registers generated textures asynchronously.
        return NativeIcon(planeTexture, 26);
    }

    internal static string RoundedCorner(bool border, int corner)
    {
        var corners = border ? borderCorners : fillCorners;
        if (corners[corner] == null)
            corners[corner] = CreateRoundedCorner(border, corner);
        return corners[corner];
    }

    private static string CreateRoundedCorner(bool border, int corner)
    {
        const int radius = RoundedCornerRadius;
        var pixels = new byte[radius * radius * 4];
        for (var y = 0; y < radius; y++)
        for (var x = 0; x < radius; x++)
        {
            var covered = 0;
            for (var sy = 0; sy < 4; sy++)
            for (var sx = 0; sx < 4; sx++)
            {
                var px = x + (sx + 0.5f) / 4f;
                var py = y + (sy + 0.5f) / 4f;
                float dx;
                float dy;
                switch (corner)
                {
                    case 1: // top right
                        dx = px;
                        dy = radius - py;
                        break;
                    case 2: // bottom left
                        dx = radius - px;
                        dy = py;
                        break;
                    case 3: // bottom right
                        dx = px;
                        dy = py;
                        break;
                    default: // top left
                        dx = radius - px;
                        dy = radius - py;
                        break;
                }

                var distance = (float)Math.Sqrt(dx * dx + dy * dy);
                var inside = distance <= radius;
                if (border ? inside && distance >= radius - 1f : inside)
                    covered++;
            }

            if (covered > 0)
                WritePixel(pixels, (y * radius + x) * 4, Color.White, covered / 16f);
        }

        var name =
            "BetterChatRounded"
            + (border ? "Border" : "Fill")
            + corner
            + "-"
            + Guid.NewGuid().ToString("N");
        MyRenderProxy.CreateGeneratedTexture(
            name,
            radius,
            radius,
            MyGeneratedTextureType.RGBA,
            data: pixels,
            generateMipmaps: false
        );
        return name;
    }

    internal static string UnreadDot()
    {
        if (dotTexture == null)
        {
            const int size = 32;
            var pixels = new byte[size * size * 4];
            var ink = new Color(173, 224, 248);
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var delta = new Vector2(x + 0.5f - size / 2f, y + 0.5f - size / 2f);
                var alpha = MathHelper.Clamp(5.5f - delta.Length(), 0, 1);
                if (alpha > 0)
                    WritePixel(pixels, (y * size + x) * 4, ink, alpha);
            }
            dotTexture = "BetterChatUnread-" + Guid.NewGuid().ToString("N");
            MyRenderProxy.CreateGeneratedTexture(
                dotTexture,
                size,
                size,
                MyGeneratedTextureType.RGBA,
                data: pixels,
                generateMipmaps: false
            );
        }
        return dotTexture;
    }

    internal static MyGuiHighlightTexture UnreadTableIcon(bool unread)
    {
        if (unread)
            return NativeIcon(UnreadDot(), 26);
        if (dotSpacerTexture == null)
        {
            dotSpacerTexture = "BetterChatUnreadSpacer-" + Guid.NewGuid().ToString("N");
            MyRenderProxy.CreateGeneratedTexture(
                dotSpacerTexture,
                1,
                1,
                MyGeneratedTextureType.RGBA,
                data: new byte[4],
                generateMipmaps: false
            );
        }
        return NativeIcon(dotSpacerTexture, 26);
    }

    internal static MyGuiHighlightTexture NativeIcon(string texture, float pixels)
    {
        var size = new Vector2(pixels);
        return new MyGuiHighlightTexture
        {
            Normal = texture,
            Highlight = texture,
            Focus = texture,
            SizePx = size,
            NormalSize = size,
            HighlightSize = size,
            FocusSize = size,
        };
    }

    private static bool ContainsPoint(Vector2[] polygon, float x, float y)
    {
        var inside = false;
        var from = polygon[polygon.Length - 1];
        foreach (var to in polygon)
        {
            if (
                (from.Y > y) != (to.Y > y)
                && x < from.X + (to.X - from.X) * (y - from.Y) / (to.Y - from.Y)
            )
                inside = !inside;
            from = to;
        }
        return inside;
    }

    private static void WritePixel(byte[] pixels, int offset, Color color, float alpha)
    {
        pixels[offset] = color.R;
        pixels[offset + 1] = color.G;
        pixels[offset + 2] = color.B;
        pixels[offset + 3] = (byte)Math.Round(alpha * 255);
    }

    internal static RectangleF GlyphBounds(MyGuiControlLabel label)
    {
        var bounds = MeasureGlyphs(
            label.Text,
            label.Font,
            label.TextScaleWithLanguage,
            visibleInk: false
        );
        return new RectangleF(
            MyGuiManager.GetNormalizedSizeFromScreenSize(bounds.Position),
            MyGuiManager.GetNormalizedSizeFromScreenSize(bounds.Size)
        );
    }

    // Single-line sprite font placement uses glyph bearings, kerning and
    // the render scale. Use atlas ink insets where the installed face matches.
    internal static RectangleF MeasureGlyphs(
        string text,
        string face,
        float textScale,
        bool visibleInk = true
    )
    {
        var font = MyGuiManager.GetFont(MyStringHash.GetOrCompute(face));
        var scale = textScale * MyGuiManager.GetSafeScreenScale() * (144f / 185f);
        var hasInsets =
            visibleInk
            && font.LineHeight == 37
            && font.Baseline == 30
            && font.AverageLineHeight == 45;
        var pen = 0f;
        var previous = '\0';
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var character in text)
        {
            if (character == '\n')
                break;
            if (!font.TryGetGlyphInfo(character, out var glyph))
                continue;

            pen += font.KernEnabled ? font.CalcKern(previous, character) : 0;
            if (
                glyph.pxWidth != 0
                && glyph.pxHeight != 0
                && !(visibleInk && char.IsWhiteSpace(character))
            )
            {
                // Match the native first-line sprite baseline.
                var topLeft = new Vector2(
                    pen + glyph.pxLeftSideBearing,
                    glyph.pxLeftSideBearing + glyph.pxHeightOffset + 3.8333333f
                );
                var bottomRight = topLeft + new Vector2(glyph.pxWidth, glyph.pxHeight);
                if (
                    hasInsets
                    && KeenFontInk.Insets.TryGetValue(character, out var insets)
                    && insets.X + insets.Z < glyph.pxWidth
                    && insets.Y + insets.W < glyph.pxHeight
                )
                {
                    topLeft += new Vector2(insets.X, insets.Y);
                    bottomRight -= new Vector2(insets.Z, insets.W);
                }
                min = Vector2.Min(min, topLeft);
                max = Vector2.Max(max, bottomRight);
            }
            pen += glyph.pxAdvanceWidth + font.Spacing;
            previous = character;
        }

        return min.X == float.MaxValue
            ? new RectangleF(0, 0, 0, 0)
            : new RectangleF(min * scale, (max - min) * scale);
    }
}

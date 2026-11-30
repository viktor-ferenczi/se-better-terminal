using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Sandbox.Engine.Networking;
using Sandbox.Game.Gui;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;
using VRageRender;
using VRageRender.Messages;

namespace ClientPlugin.Comms;

internal sealed class ChatAvatars
{
    private sealed class Avatar
    {
        internal int SourceSize;
        internal DateTime Expires;
        internal string Texture;
    }

    // Pulsar does not list the optional Steamworks assembly among its source
    // compiler references. Bind the game's copy only after Steam is active.
    private sealed class SteamImages
    {
        private delegate bool ImageSize(int handle, out uint width, out uint height);
        private delegate bool ImageRgba(int handle, byte[] bytes, int length);

        private readonly ConstructorInfo steamId = Type.GetType(
                "Steamworks.CSteamID, Steamworks.NET",
                true
            )
            .GetConstructor(new[] { typeof(ulong) });
        private readonly MethodInfo request = FriendMethod("RequestUserInformation");
        private readonly MethodInfo smallAvatar = FriendMethod("GetSmallFriendAvatar");
        private readonly MethodInfo mediumAvatar = FriendMethod("GetMediumFriendAvatar");
        private readonly MethodInfo largeAvatar = FriendMethod("GetLargeFriendAvatar");
        private readonly ImageSize imageSize = Bind<ImageSize>("GetImageSize");
        private readonly ImageRgba imageRgba = Bind<ImageRgba>("GetImageRGBA");

        private static T Bind<T>(string name)
            where T : Delegate =>
            (T)
                Type.GetType("Steamworks.SteamUtils, Steamworks.NET", true)
                    .GetMethod(name)
                    .CreateDelegate(typeof(T));

        private static MethodInfo FriendMethod(string name) =>
            Type.GetType("Steamworks.SteamFriends, Steamworks.NET", true).GetMethod(name)
            ?? throw new MissingMethodException("Steamworks.SteamFriends", name);

        internal void Request(ulong id) => request.Invoke(null, new[] { User(id), (object)false });

        private object User(ulong id) => steamId.Invoke(new object[] { id });

        private int FindAvatar(ulong id, int requested)
        {
            var avatar = requested switch
            {
                32 => smallAvatar,
                64 => mediumAvatar,
                _ => largeAvatar,
            };
            return (int)avatar.Invoke(null, new[] { User(id) });
        }

        private bool TryImageSize(int handle, out uint width, out uint height) =>
            imageSize(handle, out width, out height);

        private bool TryImageRgba(int handle, byte[] rgba) => imageRgba(handle, rgba, rgba.Length);

        internal byte[] Read(ulong id, int requested, out int size)
        {
            size = 0;
            var handle = FindAvatar(id, requested);
            if (
                handle <= 0
                || !TryImageSize(handle, out var width, out var height)
                || width < requested
                || width != height
                || width > 256
            )
                return null;

            size = (int)width;
            var rgba = new byte[size * size * 4];
            if (TryImageRgba(handle, rgba) && !IsSteamPlaceholder(rgba, size))
                for (var index = 3; index < rgba.Length; index += 4)
                    if (rgba[index] != 0)
                        return rgba;
            return null;
        }
    }

    // Steam answers with its gray "?" picture for an account without an
    // avatar and for an id no Steam account has, like a server's NPC bots.
    // Those senders get the initials tile instead. Each row is the mean gray
    // of an 8x8 grid over the picture Steam serves at 32, 64 and 184 px.
    private static readonly byte[][] SteamPlaceholders =
    {
        new byte[]
        {
            31,
            29,
            29,
            29,
            29,
            29,
            29,
            31,
            29,
            33,
            33,
            33,
            33,
            33,
            33,
            29,
            29,
            33,
            35,
            154,
            154,
            35,
            33,
            29,
            29,
            33,
            37,
            57,
            147,
            38,
            33,
            29,
            29,
            33,
            34,
            66,
            118,
            34,
            33,
            29,
            29,
            33,
            34,
            61,
            68,
            34,
            33,
            29,
            29,
            33,
            33,
            45,
            48,
            33,
            33,
            29,
            31,
            29,
            29,
            29,
            29,
            29,
            29,
            31,
        },
        new byte[]
        {
            30,
            31,
            31,
            31,
            31,
            31,
            31,
            30,
            31,
            34,
            34,
            43,
            40,
            34,
            34,
            31,
            31,
            34,
            54,
            167,
            168,
            41,
            34,
            31,
            31,
            34,
            41,
            45,
            160,
            43,
            34,
            31,
            31,
            34,
            34,
            91,
            107,
            34,
            34,
            31,
            31,
            34,
            34,
            73,
            60,
            34,
            34,
            31,
            31,
            34,
            34,
            51,
            45,
            34,
            34,
            31,
            30,
            31,
            31,
            31,
            31,
            31,
            31,
            30,
        },
        new byte[]
        {
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            45,
            46,
            34,
            34,
            34,
            34,
            34,
            72,
            203,
            207,
            72,
            34,
            34,
            34,
            34,
            51,
            53,
            179,
            87,
            34,
            34,
            34,
            34,
            34,
            107,
            151,
            34,
            34,
            34,
            34,
            34,
            34,
            100,
            86,
            34,
            34,
            34,
            34,
            34,
            34,
            63,
            57,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
            34,
        },
    };

    internal static bool IsSteamPlaceholder(byte[] rgba, int size)
    {
        var sums = new int[64];
        var counts = new int[64];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var offset = (y * size + x) * 4;
            int r = rgba[offset],
                g = rgba[offset + 1],
                b = rgba[offset + 2];
            // The placeholder is gray, so a colored pixel means a real avatar.
            if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 16)
                return false;
            var cell = y * 8 / size * 8 + x * 8 / size;
            sums[cell] += r + g + b;
            counts[cell] += 3;
        }
        return SteamPlaceholders.Any(reference =>
            Enumerable
                .Range(0, 64)
                .All(cell => Math.Abs(sums[cell] / counts[cell] - reference[cell]) <= 24)
        );
    }

    private readonly Dictionary<ulong, Avatar> avatars = new();
    private readonly Dictionary<Color, string> initialsTextures = new();
    private readonly List<string> retiredTextures = new();
    private readonly string prefix = "BetterChatAvatar-" + Guid.NewGuid().ToString("N") + "-";
    private DateTime nextPoll;
    private SteamImages steam;
    private bool steamFailed;
    private long nextTexture;
    private int framesWithoutChat;

    internal static bool SteamOnline =>
        MyGameService.IsActive
        && MyGameService.IsOnline
        && MyGameService.Service.ServiceName == "Steam";

    internal static string Initials(string name)
    {
        var words = (name ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return "?";
        var first = StringInfo.GetTextElementEnumerator(words[0]);
        first.MoveNext();
        var initials = first.GetTextElement();
        if (words.Length > 1)
            initials += StringInfo.GetNextTextElement(words[1]);
        else if (first.MoveNext())
            initials += first.GetTextElement();
        return initials.ToUpperInvariant();
    }

    internal static int SourceSizeFor(int tilePixels) =>
        tilePixels <= 32 ? 32
        : tilePixels <= 64 ? 64
        : 128;

    internal string Get(ulong id, int tilePixels)
    {
        if (id == 0 || steamFailed)
            return null;
        try
        {
            var sourceSize = SourceSizeFor(tilePixels);
            if (!avatars.TryGetValue(id, out var avatar))
            {
                steam ??= new SteamImages();
                steam.Request(id);
                avatar = new Avatar();
                avatars.Add(id, avatar);
            }
            if (avatar.SourceSize != sourceSize)
            {
                Retire(avatar.Texture);
                avatar.Texture = null;
                avatar.SourceSize = sourceSize;
                avatar.Expires = DateTime.UtcNow.AddSeconds(10);
                avatar.Texture = Load(id, sourceSize);
            }
            return avatar.Texture;
        }
        catch (Exception error)
        {
            DisableSteam(error);
            return null;
        }
    }

    internal bool Update()
    {
        ReleaseRetiredTextures();
        var now = DateTime.UtcNow;
        if (steamFailed || avatars.Count == 0 || now < nextPoll)
            return false;
        nextPoll = now.AddMilliseconds(500);
        if (!SteamOnline)
        {
            Clear();
            return true;
        }

        try
        {
            var changed = false;
            foreach (
                var entry in avatars.Where(entry =>
                    entry.Value.Texture == null && entry.Value.Expires > now
                )
            )
            {
                entry.Value.Texture = Load(entry.Key, entry.Value.SourceSize);
                changed |= entry.Value.Texture != null;
            }
            return changed;
        }
        catch (Exception error)
        {
            DisableSteam(error);
            return true;
        }
    }

    private void DisableSteam(Exception error)
    {
        steamFailed = true;
        Clear();
        MyLog.Default.WriteLineAndConsole(
            "Better Chat: Steam avatars unavailable. " + error.GetBaseException().Message
        );
    }

    private string Load(ulong id, int sourceSize)
    {
        var rgba = steam.Read(id, sourceSize, out var size);
        if (rgba == null)
            return null;

        return CreateTile(ChatArt.RoundedAvatar(Color.Transparent, size, rgba), size);
    }

    internal string GetInitialsTexture(Color background)
    {
        if (!initialsTextures.TryGetValue(background, out var texture))
        {
            const int size = ChatArt.InitialsAvatarSize;
            texture = CreateTile(ChatArt.RoundedAvatar(background, size), size);
            initialsTextures.Add(background, texture);
        }
        return texture;
    }

    private string CreateTile(byte[] pixels, int size)
    {
        var texture = prefix + nextTexture++;
        MyRenderProxy.CreateGeneratedTexture(
            texture,
            size,
            size,
            MyGeneratedTextureType.RGBA,
            data: pixels,
            generateMipmaps: false
        );
        return texture;
    }

    internal void Clear()
    {
        foreach (var avatar in avatars.Values)
            Retire(avatar.Texture);
        avatars.Clear();
    }

    private void Retire(string texture)
    {
        if (texture == null)
            return;
        retiredTextures.Add(texture);
        framesWithoutChat = 0;
    }

    private void ReleaseRetiredTextures()
    {
        if (retiredTextures.Count == 0)
            return;
        // Either view can retain an old texture through a redraw or modal.
        // Give queued sprites time to drain after both views close.
        if (
            MyGuiScreenTerminal.IsOpen || MyScreenManager.ExistsScreenOfType(typeof(SideChatScreen))
        )
        {
            framesWithoutChat = 0;
            return;
        }
        if (++framesWithoutChat < 4)
            return;

        foreach (var texture in retiredTextures)
            MyRenderProxy.DestroyGeneratedTexture(texture);
        retiredTextures.Clear();
    }
}

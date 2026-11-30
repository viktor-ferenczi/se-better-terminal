using System;
using System.IO;
using HarmonyLib;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using VRage.Plugins;
using VRage.Utils;

namespace AvatarProbe;

// Test hook of avatar_rig.py (SE-2102). It stands in for Steam on a client
// without it, the way Steam answers for a sebot NPC: Steamworks' avatar calls
// return Steam's own gray "?" picture, read from the raw RGBA files
// avatar_32blank.rgba, avatar_64blank.rgba and avatar_184blank.rgba in
// AVATARPROBE_BLANKS. Better Terminal's code runs unchanged; only Steamworks
// answers are faked, and only for the probe's NPC. Once a world is loaded,
// the probe adds a Global message from an identity named "Taxi1".
public class Probe : IPlugin
{
    private static long npc;
    private static string blanks;
    private bool patched;
    private MySession session;

    public void Init(object gameInstance) =>
        blanks = Environment.GetEnvironmentVariable("AVATARPROBE_BLANKS");

    public void Update()
    {
        if (!patched)
            patched = TryPatch();
        var current = MySession.Static;
        if (!patched || current?.LocalHumanPlayer == null || ReferenceEquals(current, session))
            return;
        session = current;
        npc = current.Players.CreateNewIdentity("Taxi1").IdentityId;
        current.ChatSystem.ChatHistory.EnqueueMessage(
            "I can take you to any of the seven stations, or a specific GPS coordinate.",
            ChatChannel.Global,
            npc
        );
        MyLog.Default.WriteLine($"AvatarProbe: Taxi1 (identity {npc}) said hello");
    }

    public void Dispose() { }

    private static bool TryPatch()
    {
        var state = AccessTools.TypeByName("ClientPlugin.Comms.ChatState");
        if (state == null)
            return false;
        var harmony = new Harmony("AvatarProbe");
        void Prefix(Type type, string method, string probe) =>
            harmony.Patch(
                AccessTools.Method(type, method),
                new HarmonyMethod(typeof(Probe), probe)
            );
        Prefix(state, "Avatar", nameof(Avatar));
        Prefix(AccessTools.TypeByName("ClientPlugin.Comms.ChatAvatars"), "Update", nameof(NoPolls));
        var friends = AccessTools.TypeByName("Steamworks.SteamFriends");
        var utils = AccessTools.TypeByName("Steamworks.SteamUtils");
        Prefix(friends, "RequestUserInformation", nameof(Requested));
        Prefix(friends, "GetSmallFriendAvatar", nameof(Small));
        Prefix(friends, "GetMediumFriendAvatar", nameof(Medium));
        Prefix(friends, "GetLargeFriendAvatar", nameof(Large));
        Prefix(utils, "GetImageSize", nameof(ImageSize));
        Prefix(utils, "GetImageRGBA", nameof(ImageRgba));
        MyLog.Default.WriteLine("AvatarProbe: Steamworks avatar calls stand in for Steam");
        return true;
    }

    // Steam is asked about the NPC only; everyone else has no Steam avatar.
    private static bool Avatar(
        long identity,
        int tilePixels,
        object ___avatars,
        ref string __result
    )
    {
        __result =
            identity == npc && npc != 0
                ? (string)
                    AccessTools
                        .Method(___avatars.GetType(), "Get")
                        .Invoke(___avatars, new object[] { 76561202000000001UL, tilePixels })
                : null;
        return false;
    }

    // Without Steam online the plugin would drop its avatars every half second.
    private static bool NoPolls(ref bool __result)
    {
        __result = false;
        return false;
    }

    private static bool Requested(ref bool __result)
    {
        __result = false;
        return false;
    }

    // The image handle is the picture's size.
    private static bool Small(ref int __result) => Handle(32, ref __result);

    private static bool Medium(ref int __result) => Handle(64, ref __result);

    private static bool Large(ref int __result) => Handle(184, ref __result);

    private static bool Handle(int size, ref int __result)
    {
        __result = size;
        return false;
    }

    private static bool ImageSize(int __0, ref uint __1, ref uint __2, ref bool __result)
    {
        __1 = __2 = (uint)__0;
        __result = true;
        return false;
    }

    private static bool ImageRgba(int __0, byte[] __1, ref bool __result)
    {
        var rgba = File.ReadAllBytes(Path.Combine(blanks, $"avatar_{__0}blank.rgba"));
        __result = rgba.Length == __1.Length;
        if (__result)
            rgba.CopyTo(__1, 0);
        return false;
    }
}

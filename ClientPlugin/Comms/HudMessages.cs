using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.Gui;
using Sandbox.ModAPI;

namespace ClientPlugin.Comms;

internal static partial class CommsFeature
{
    // Side Chat replaces the HUD chat. Mods, scripts and the game's own chat
    // commands show messages that never enter the chat history: take them here.
    [HarmonyPatch(typeof(MyHudChat), "AddChatItem")]
    private static class HudOnlyMessages
    {
        private static void Postfix(MyChatItem __0)
        {
            if (Enabled)
                ChatState.QueueHud(__0.Sender, __0.Message);
        }
    }

    // These show a message on the HUD and add it to the chat history as well.
    [HarmonyPatch]
    private static class RecordedMessages
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            new[]
            {
                AccessTools.Method(typeof(MyHudChat), "OnMultiplayer_ChatMessageReceived"),
                AccessTools.Method(typeof(MyHudChat), nameof(MyHudChat.ShowMessageColoredSP)),
                AccessTools.Method(
                    typeof(MyHudChat),
                    nameof(MyHudChat.multiplayer_ScriptedChatMessageReceived)
                ),
                AccessTools.Method("Sandbox.Game.Gui.MyGuiScreenChat:OnChatBotResponse"),
            };

        private static void Prefix() => ChatState.RecordingHistory++;

        private static void Finalizer() => ChatState.RecordingHistory--;
    }

    // Mods check this before they read keys, and Text HUD API opens its menu
    // with F2 only while it is true. The game knows only its own chat screen.
    [HarmonyPatch(
        typeof(MyGuiModHelpers),
        nameof(MyGuiModHelpers.ChatEntryVisible),
        MethodType.Getter
    )]
    private static class ModChatEntry
    {
        private static void Postfix(ref bool __result) =>
            __result |= SideChatEnabled && SideChatScreen.ComposerVisible;
    }
}

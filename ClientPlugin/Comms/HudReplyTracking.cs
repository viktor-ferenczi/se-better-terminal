using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sandbox.Game.Gui;
using Sandbox.Game.GUI.HudViewers;
using Sandbox.Game.Screens.Helpers.RadialMenuActions;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Game.ModAPI;
using VRage.GameServices;
using VRageMath;

namespace ClientPlugin.Comms;

internal static class HudReplyTracking
{
    private const string HudScreen = "Sandbox.Game.Gui.MyGuiScreenChat";
    private static bool openingShortcut;
    private static bool submittingShortcut;
    private static WeakReference<object> shortcutScreen;

    internal static void OpenShortcut()
    {
        openingShortcut = true;
        try
        {
            new MyActionChat().OpenChatScreen();
        }
        finally
        {
            openingShortcut = false;
        }
    }

    internal static bool BeginSubmit(object screen)
    {
        if (
            shortcutScreen == null
            || !shortcutScreen.TryGetTarget(out var opened)
            || !ReferenceEquals(opened, screen)
        )
            return false;
        submittingShortcut = true;
        return true;
    }

    internal static void EndSubmit() => submittingShortcut = false;

    [HarmonyPatch]
    private static class ShortcutScreen
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Constructor(AccessTools.TypeByName(HudScreen), new[] { typeof(Vector2) });

        private static void Postfix(object __instance)
        {
            if (openingShortcut)
                shortcutScreen = new WeakReference<object>(__instance);
        }
    }

    [HarmonyPatch]
    private static class Sending
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(HudScreen + ":SendChatMessage");

        private static void Prefix(string __0)
        {
            var chat = MySession.Static?.ChatSystem;
            var state = CommsFeature.State;
            if (
                !submittingShortcut
                || !CommsFeature.SideChatEnabled
                || chat == null
                || !state.CanSend(chat.CurrentChannel, chat.CurrentTarget)
            )
                return;

            var sentAt = DateTime.UtcNow;
            state.Update(forceHistory: true);
            state.ExpectHudReply(
                chat.CurrentChannel,
                chat.CurrentTarget,
                __0,
                sentAt,
                VisibleItems()
            );
        }
    }

    [HarmonyPatch(typeof(MyHudChat), "OnMultiplayer_ChatMessageReceived")]
    private static class PacketShown
    {
        private static void Prefix(MyHudChat __instance, out int __state) =>
            __state = __instance.Timestamp;

        private static void Postfix(
            MyHudChat __instance,
            ulong __0,
            ChatChannel __2,
            long __3,
            ChatMessageCustomData? __4,
            int __state
        )
        {
            if (
                !CommsFeature.SideChatEnabled
                || __instance.Timestamp == __state
                || MySession.Static == null
            )
                return;
            var item = __instance.Messages.LastOrDefault();
            var sender = __4?.SenderId is ulong custom
                ? (long)custom
                : MySession.Static.Players.TryGetIdentityId(__0);
            if (__2 == ChatChannel.BroadcastController || __2 == ChatChannel.GlobalScripted)
                CommsFeature.State.TrackHudItem(item, ChatChannel.GlobalScripted, 0, 0);
            else
                CommsFeature.State.TrackHudItem(item, __2, sender, __3);
        }
    }

    [HarmonyPatch(typeof(MyHudChat), nameof(MyHudChat.multiplayer_ScriptedChatMessageReceived))]
    private static class ScriptShown
    {
        private static void Postfix(MyHudChat __instance)
        {
            if (CommsFeature.SideChatEnabled)
                CommsFeature.State.TrackHudItem(
                    __instance.Messages.LastOrDefault(),
                    ChatChannel.GlobalScripted,
                    0,
                    0
                );
        }
    }

    private sealed class Layout
    {
        internal readonly List<float> Bottoms = new();
        internal MyChatItem[] Items = Array.Empty<MyChatItem>();
    }

    private static readonly ConditionalWeakTable<MyHudControlChat, Layout> Layouts = new();

    [HarmonyPatch(typeof(MyHudControlChat), "UpdateText")]
    private static class HudLayout
    {
        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions
        )
        {
            var clear = AccessTools.Method(
                typeof(MyGuiControlBase),
                nameof(MyGuiControlBase.Clear)
            );
            var append = AccessTools.Method(
                typeof(MyGuiControlMultilineText),
                nameof(MyGuiControlMultilineText.AppendLine)
            );
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(clear) || instruction.Calls(append))
                {
                    var replacement = instruction.Calls(clear)
                        ? nameof(BeginLayout)
                        : nameof(FinishLine);
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(HudLayout), replacement);
                }
                yield return instruction;
            }
        }

        private static void BeginLayout(MyHudControlChat control)
        {
            control.Clear();
            if (!CommsFeature.SideChatEnabled)
            {
                Layouts.Remove(control);
                return;
            }
            var layout = Layouts.GetValue(control, _ => new Layout());
            layout.Bottoms.Clear();
            layout.Items = MyHud.Chat.Messages.ToArray();
        }

        private static void FinishLine(MyHudControlChat control)
        {
            if (CommsFeature.SideChatEnabled)
                Layouts.GetValue(control, _ => new Layout()).Bottoms.Add(control.TextSize.Y);
            control.AppendLine();
        }
    }

    private static IEnumerable<MyChatItem> VisibleItems()
    {
        var widget = MyHud.Chat.ChatControl;
        if (
            widget?.Visible != true
            || widget.Visibility == MyHudControlChat.MyChatVisibilityEnum.AlwaysHidden
            || !Layouts.TryGetValue(widget, out var layout)
            || layout.Bottoms.Count != layout.Items.Length
        )
            yield break;

        var scrollTop = widget.ScrollbarV.Value;
        var scrollBottom =
            scrollTop + widget.TextSizeWithScrolling.Y - widget.TextPadding.SizeChange.Y;
        for (var index = 0; index < layout.Items.Length; index++)
        {
            var top = index == 0 ? 0 : layout.Bottoms[index - 1];
            if (layout.Bottoms[index] > scrollTop && top < scrollBottom)
                yield return layout.Items[index];
        }
    }
}

internal sealed partial class ChatState
{
    private sealed class HudOrigin
    {
        internal ChatChannel Channel;
        internal long Sender;
        internal long Target;
    }

    private sealed class HudReply
    {
        internal ChatChannel Channel;
        internal long Target;
        internal string Text;
        internal DateTime SentAt;
        internal HashSet<ChatEntry> Read;
    }

    private ConditionalWeakTable<MyChatItem, HudOrigin> hudOrigins = new();
    private readonly List<HudReply> pendingHudReplies = new();

    private void ResetHudReads()
    {
        hudOrigins = new ConditionalWeakTable<MyChatItem, HudOrigin>();
        pendingHudReplies.Clear();
    }

    internal void TrackHudItem(MyChatItem item, ChatChannel channel, long sender, long target)
    {
        if (item != null)
            hudOrigins.GetValue(
                item,
                _ => new HudOrigin
                {
                    Channel = channel,
                    Sender = sender,
                    Target = target,
                }
            );
    }

    internal static bool IsRecentHudMessage(DateTime shown, DateTime reply) =>
        shown <= reply && (reply - shown).TotalMilliseconds <= MyHudControlChat.FADE_OUT_TIME;

    internal void ExpectHudReply(
        ChatChannel channel,
        long target,
        string text,
        DateTime sentAt,
        IEnumerable<MyChatItem> shown
    )
    {
        pendingHudReplies.RemoveAll(reply => (sentAt - reply.SentAt).TotalSeconds > 30);
        var read = new HashSet<ChatEntry>();
        foreach (var item in shown)
        {
            var timestamp = item.Timestamp.ToUniversalTime();
            if (
                !IsRecentHudMessage(timestamp, sentAt)
                || !hudOrigins.TryGetValue(item, out var origin)
            )
                continue;

            var entry = unread
                .Where(message =>
                    !read.Contains(message)
                    && message.Channel == origin.Channel
                    && message.Sender == origin.Sender
                    && message.Target == origin.Target
                    && message.Text == item.Message
                    && IsRecentHudMessage(message.Timestamp, sentAt)
                )
                .OrderBy(message => Math.Abs((message.Timestamp - timestamp).Ticks))
                .FirstOrDefault();
            if (entry != null)
                read.Add(entry);
        }
        if (read.Count != 0)
            pendingHudReplies.Add(
                new HudReply
                {
                    Channel = channel,
                    Target = target,
                    Text = text,
                    SentAt = sentAt,
                    Read = read,
                }
            );
    }

    private void ConfirmHudReply(ChatEntry echo)
    {
        var now = DateTime.UtcNow;
        pendingHudReplies.RemoveAll(reply => (now - reply.SentAt).TotalSeconds > 30);
        var match = pendingHudReplies.FindIndex(reply =>
            reply.Channel == echo.Channel && reply.Target == echo.Target && reply.Text == echo.Text
        );
        if (match < 0)
            return;

        var reply = pendingHudReplies[match];
        unread.ExceptWith(reply.Read);
        foreach (var message in reply.Read)
        {
            if (
                ConversationKey(message) is { } key
                && (!lastViewed.TryGetValue(key, out var viewed) || viewed < reply.SentAt)
            )
                lastViewed[key] = reply.SentAt;
        }
        pendingHudReplies.RemoveAt(match);
    }
}

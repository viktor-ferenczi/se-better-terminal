using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sandbox;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Gui;
using Sandbox.Game.GUI.HudViewers;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.ModAPI;
using VRage.Utils;

namespace ClientPlugin.Comms;

internal static partial class CommsFeature
{
    private static bool wasEnabled;
    private static SideChatScreen passiveSideChat;
    internal static ChatState State { get; private set; }
    internal static bool TerminalEnabled => State != null && Config.Current.EnableTerminalComms;
    internal static bool SideChatEnabled => State != null && Config.Current.EnableSideChat;

    internal static void InvalidatePassiveSideChat() => passiveSideChat = null;
    private static bool Enabled => TerminalEnabled || SideChatEnabled;
    internal static string ChatBindingLabel =>
        MyInput
            .Static.GetGameControl(MyControlsSpace.CHAT_SCREEN)
            ?.ToStringBuilder("Unbound")
            .ToString()
        ?? "Unbound";

    internal static void Initialize()
    {
        State = new ChatState();
    }

    internal static void Update()
    {
        var enabled = Enabled;
        if (enabled)
            State.Update();
        else if (wasEnabled)
            State.Suspend();
        else
            State?.ReleaseRetiredAvatars();

        if (passiveSideChat != null && (!SideChatEnabled || !passiveSideChat.IsCurrentSession))
            passiveSideChat = null;
        wasEnabled = enabled;
        PlayerInteract.UpdateHighlight();
    }

    internal static void Shutdown()
    {
        PlayerInteract.ClearHighlight();
        passiveSideChat = null;
        State?.Suspend();
        State = null;
        wasEnabled = false;
    }

    [HarmonyPatch(typeof(MyGuiScreenTerminal), "CreateChatPageControls")]
    private static class TerminalPage
    {
        internal static readonly ConditionalWeakTable<MyGuiScreenTerminal, CommsPage> Pages = new();

        private static void Postfix(MyGuiScreenTerminal __instance, MyGuiControlTabPage __0)
        {
            Pages.Remove(__instance);
            Pages.Add(__instance, new CommsPage(__instance, __0, State));
        }
    }

    [HarmonyPatch(typeof(MyGuiScreenTerminal), nameof(MyGuiScreenTerminal.tabs_OnPageChanged))]
    private static class TerminalSelection
    {
        private static void Postfix(
            MyGuiScreenTerminal __instance,
            MyGuiControlTabControl ___m_terminalTabs
        )
        {
            if (TerminalPage.Pages.TryGetValue(__instance, out var page))
                page.OnTabChanged(
                    TerminalEnabled
                        && ___m_terminalTabs.SelectedPage == (int)MyTerminalPageEnum.Comms
                );
        }
    }

    [HarmonyPatch(typeof(MyGuiScreenTerminal), nameof(MyGuiScreenTerminal.HandleInput))]
    private static class TerminalInput
    {
        private static bool Prefix(
            MyGuiScreenTerminal __instance,
            MyGuiControlTabControl ___m_terminalTabs
        )
        {
            if (!TerminalPage.Pages.TryGetValue(__instance, out var page))
                return true;
            page.OnTabChanged(
                TerminalEnabled && ___m_terminalTabs.SelectedPage == (int)MyTerminalPageEnum.Comms
            );
            return !page.HandleInput();
        }
    }

    // An alternate shortcut opens the same screen as Keen's radial quick-chat
    // action. Handle it before the builder can act on the unmodified key.
    [HarmonyPatch(typeof(MyGuiScreenGamePlay), nameof(MyGuiScreenGamePlay.HandleInput))]
    private static class HudShortcut
    {
        private static bool Prefix(MyGuiScreenGamePlay __instance)
        {
            if (
                !SideChatEnabled
                || MyScreenManager.GetScreenWithFocus() != __instance
                || !CanOpenChat()
            )
                return true;

            var input = MyInput.Static;
            var key = State.Options.QuickChatKey;
            if (
                key == MyKeys.None
                || !input.IsNewKeyPressed(key)
                || !input.IsAnyShiftKeyPressed()
                || input.IsAnyCtrlKeyPressed()
                || input.IsAnyAltKeyPressed()
            )
                return true;

            // Keep explicit modifier chords assigned to other game actions.
            var otherChord = input
                .GetGameControlsList()
                .Any(control =>
                    (
                        (
                            control.GetKeyboardControl() == key
                            && control.GetKeyboardModifier() == MyKeyboardModifiers.Shift
                        )
                        || (
                            control.GetSecondKeyboardControl() == key
                            && control.GetSecondKeyboardModifier() == MyKeyboardModifiers.Shift
                        )
                    ) && control.IsNewPressed()
                );
            if (otherChord)
                return true;

            HudReplyTracking.OpenShortcut();
            return false;
        }
    }

    [HarmonyPatch(typeof(MyGuiScreenGamePlay), nameof(MyGuiScreenGamePlay.HandleUnhandledInput))]
    private static class EnhancedShortcut
    {
        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions
        )
        {
            var code = instructions.ToList();
            var chat = AccessTools.Field(
                typeof(MyControlsSpace),
                nameof(MyControlsSpace.CHAT_SCREEN)
            );
            var stockCheck = AccessTools.Method(
                typeof(MyControllerHelper),
                nameof(MyControllerHelper.IsControl),
                new[]
                {
                    typeof(MyStringId),
                    typeof(MyStringId),
                    typeof(MyControlStateType),
                    typeof(bool),
                    typeof(bool),
                }
            );

            // The control ID is followed by the state and device defaults, then
            // the stock predicate. Leave the rest of gameplay input in place.
            var index = code.FindIndex(instruction => instruction.LoadsField(chat));
            if (index < 0 || index + 4 >= code.Count || !code[index + 4].Calls(stockCheck))
                throw new InvalidOperationException(
                    "Better Chat could not locate the game's quick-chat binding."
                );
            code[index + 4].operand = AccessTools.Method(
                typeof(EnhancedShortcut),
                nameof(RouteChat)
            );
            return code;
        }

        private static bool RouteChat(
            MyStringId context,
            MyStringId binding,
            MyControlStateType type,
            bool joystickOnly,
            bool useXinput
        )
        {
            if (!SideChatEnabled)
            {
                var pressed = MyControllerHelper.IsControl(
                    context,
                    binding,
                    type,
                    joystickOnly,
                    useXinput
                );
                // Without Quick Chat, Ctrl with the chat key still opens Better Comms.
                if (
                    !pressed
                    || !TerminalEnabled
                    || !MyInput.Static.IsAnyCtrlKeyPressed()
                    || !(MyScreenManager.GetScreenWithFocus() is MyGuiScreenGamePlay)
                    || !CanOpenChat()
                )
                    return pressed;
                OpenTerminalComms(MySession.Static.LocalCharacter, null, 0);
                return false;
            }

            if (
                !(MyScreenManager.GetScreenWithFocus() is MyGuiScreenGamePlay)
                || !CanOpenChat()
                || !MyControllerHelper.IsControl(context, binding, type, joystickOnly, useXinput)
            )
                return false;

            // The builder handles its binding before stock chat input. Let a
            // shared mount-point key remain a build action in that context.
            if (
                MyCubeBuilder.Static is { } builder
                && (builder.IsActivated || builder.IsBuildMode)
                && MyInput.Static.IsNewGameControlPressed(MyControlsSpace.CUBE_DEFAULT_MOUNTPOINT)
            )
                return false;

            // Ctrl with the chat key goes straight to the full Comms screen.
            if (MyInput.Static.IsAnyCtrlKeyPressed())
            {
                var (audience, target) = State.SideChat.Selection;
                OpenTerminalComms(
                    MySession.Static.LocalCharacter,
                    SideChatScreen.GameChannel(audience),
                    target
                );
                return false;
            }

            OpenSideChat();
            return false;
        }
    }

    private static void OpenSideChat(long directTarget = 0)
    {
        State.Update(forceHistory: true);
        if (directTarget != 0)
        {
            State.SideChat.SelectDirect(directTarget, State.PlayerName(directTarget));
            State.Visit(ChatChannel.Private, directTarget);
        }
        // Unread whispers come first: open on the latest one.
        else if (State.LatestUnreadWhisper() is var sender and not 0)
        {
            State.SideChat.SelectDirect(sender, State.PlayerName(sender));
            State.Visit(ChatChannel.Private, sender);
        }
        else if (Config.Current.SideChatReplyToLatest)
            State.OpenLatestSideReply();
        MyGuiSandbox.AddScreen(new SideChatScreen(State));
    }

    internal static bool PassiveSideChatVisible =>
        SideChatEnabled
        && State.OwnIdentity != 0
        && MySession.Static?.LocalCharacter != null
        && MyHud.IsVisible
        && !MyHud.MinimalHud
        && !MyHud.CutsceneHud
        && MyScreenManager.GetScreenWithFocus() is MyGuiScreenGamePlay
        && !MyScreenManager.ExistsScreenOfType(typeof(SideChatScreen));

    [HarmonyPatch(typeof(MyGuiScreenHudSpace), nameof(MyGuiScreenHudSpace.Draw))]
    private static class PassiveSideChatView
    {
        private static void Postfix(bool __result)
        {
            if (!__result || !PassiveSideChatVisible)
                return;
            passiveSideChat ??= new SideChatScreen(State, composing: false);
            passiveSideChat.DrawPassive();
        }
    }

    [HarmonyPatch(typeof(MyHudControlChat), nameof(MyHudControlChat.Draw))]
    private static class SideChatBackdrop
    {
        // Keep Keen's rendering for the stock quick-chat screen and whenever
        // neither Side Chat presentation owns the HUD.
        private static bool Prefix() =>
            !SideChatEnabled
            || (
                !PassiveSideChatVisible
                && !MyScreenManager.ExistsScreenOfType(typeof(SideChatScreen))
            );
    }

    private static bool CanOpenChat() =>
        !MyGuiScreenTerminal.IsOpen
        && !MyGuiScreenGamePlay.DisableInput
        && !MySandboxGame.IsPaused
        && !VRage.Profiler.MyRenderProfiler.ProfilerVisible
        && MySession.Static?.LocalCharacter != null
        && MySession.Static.ControlledEntity != null;

    internal static bool OpenTerminalComms(
        MyCharacter character,
        ChatChannel? channel,
        long target,
        bool selectStockWhisper = false
    )
    {
        if (character == null)
            return false;
        MyGuiScreenTerminal.Show(MyTerminalPageEnum.Comms, character, character);
        if (
            MyGuiScreenGamePlay.ActiveGameplayScreen is not MyGuiScreenTerminal terminal
            || MyGuiScreenTerminal.GetCurrentScreen() != MyTerminalPageEnum.Comms
        )
            return false;
        if (TerminalPage.Pages.TryGetValue(terminal, out var page))
        {
            if (
                TerminalEnabled
                && channel is { } audience
                && (audience != ChatChannel.Private || target != 0)
            )
                page.Select(audience, target);
            else if (!TerminalEnabled && selectStockWhisper)
                page.SelectStockWhisper(target);
        }
        return true;
    }

    // Set while a send the player confirmed runs the original method again.
    private static bool gpsConfirmed;

    [HarmonyPatch]
    private static class StockTerminalGps
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method("Sandbox.Game.Gui.MyTerminalChatController:SendMessage");

        private static bool Prefix(
            object __instance,
            MethodBase __originalMethod,
            MyGuiControlTextbox ___m_chatbox,
            MyGuiControlListbox ___m_playerList,
            MyGuiControlListbox ___m_factionList,
            MyGuiControlListbox.Item ___m_globalItem
        )
        {
            if (!Enabled || gpsConfirmed)
                return true;

            // The same choice of audience as in the game's SendMessage
            ChatChannel channel;
            var player = ___m_playerList.SelectedItems.FirstOrDefault();
            if (player == null)
                channel = ChatChannel.Faction;
            else if (ReferenceEquals(player, ___m_globalItem))
                channel = ChatChannel.Global;
            else
                return true;

            var text = ___m_chatbox.Text;
            switch (State.GpsRule(channel, text, protectGlobalGps: TerminalEnabled).Rule)
            {
                case GpsSharing.Allow:
                    return true;
                case GpsSharing.Deny:
                    ChatState.NotifyGpsBlocked(channel);
                    return false;
            }
            ChatState.ConfirmGps(
                text,
                channel,
                () => SendConfirmed(() => __originalMethod.Invoke(__instance, null))
            );
            return false;
        }
    }

    private static void SendConfirmed(Action send)
    {
        gpsConfirmed = true;
        try
        {
            send();
        }
        finally
        {
            gpsConfirmed = false;
        }
    }

    [HarmonyPatch]
    private static class HudGps
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method("Sandbox.Game.Gui.MyGuiScreenChat:OnInputFieldActivated");

        private static bool Prefix(
            object __instance,
            MethodBase __originalMethod,
            MyGuiControlTextbox __0,
            out bool __state
        )
        {
            __state = false;
            if (!Enabled)
                return true;
            var chat = MySession.Static?.ChatSystem;
            var gps =
                chat == null || gpsConfirmed
                    ? (Rule: GpsSharing.Allow, Channel: ChatChannel.Global)
                    : State.GpsRule(
                        chat.CurrentChannel,
                        __0.Text,
                        chatCommands: true,
                        protectGlobalGps: TerminalEnabled
                    );
            switch (gps.Rule)
            {
                case GpsSharing.Allow:
                    if (chat != null)
                        State.NoteCommand(chat.CurrentChannel, chat.CurrentTarget, __0.Text);
                    __state = HudReplyTracking.BeginSubmit(__instance);
                    return true;
                case GpsSharing.Deny:
                    ChatState.NotifyGpsBlocked(gps.Channel);
                    return false;
            }
            ChatState.ConfirmGps(
                __0.Text,
                gps.Channel,
                () => SendConfirmed(() => __originalMethod.Invoke(__instance, new object[] { __0 }))
            );
            return false;
        }

        private static void Finalizer(bool __state)
        {
            if (__state)
                HudReplyTracking.EndSubmit();
        }
    }
}

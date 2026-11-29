using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sandbox;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Gui;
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
    internal static ChatState State { get; private set; }
    internal static bool Enabled => State != null && Config.Current.EnableEnhancedComms;
    internal static string ChatBindingLabel =>
        MyInput
            .Static.GetGameControl(MyControlsSpace.CHAT_SCREEN)
            ?.ToStringBuilder("Unbound")
            .ToString()
        ?? "Unbound";

    internal static void Initialize() => State = new ChatState();

    internal static void Update()
    {
        var enabled = Enabled;
        if (enabled)
            State.Update();
        else if (wasEnabled)
            State.Suspend();
        else
            State?.ReleaseRetiredAvatars();
        wasEnabled = enabled;
        PlayerInteract.UpdateHighlight();
    }

    internal static void Shutdown()
    {
        PlayerInteract.ClearHighlight();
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
                    Enabled && ___m_terminalTabs.SelectedPage == (int)MyTerminalPageEnum.Comms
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
                Enabled && ___m_terminalTabs.SelectedPage == (int)MyTerminalPageEnum.Comms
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
            if (MyScreenManager.GetScreenWithFocus() != __instance || !CanOpenChat())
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
            if (!Enabled)
                return MyControllerHelper.IsControl(
                    context,
                    binding,
                    type,
                    joystickOnly,
                    useXinput
                );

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

            var session = MySession.Static;
            MyGuiScreenTerminal.Show(
                MyTerminalPageEnum.Comms,
                session.LocalCharacter,
                session.ControlledEntity.Entity
            );
            return !MyGuiScreenTerminal.IsOpen;
        }
    }

    private static bool CanOpenChat() =>
        Enabled
        && !MyGuiScreenTerminal.IsOpen
        && !MyGuiScreenGamePlay.DisableInput
        && !MySandboxGame.IsPaused
        && !VRage.Profiler.MyRenderProfiler.ProfilerVisible
        && MySession.Static?.LocalCharacter != null
        && MySession.Static.ControlledEntity != null;

    [HarmonyPatch]
    private static class StockTerminalGps
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method("Sandbox.Game.Gui.MyTerminalChatController:SendMessage");

        private static bool Prefix(
            MyGuiControlTextbox ___m_chatbox,
            MyGuiControlListbox ___m_playerList,
            MyGuiControlListbox.Item ___m_globalItem
        )
        {
            if (
                !Enabled
                || !ReferenceEquals(___m_playerList.SelectedItems.FirstOrDefault(), ___m_globalItem)
                || !State.BlocksGps(ChatChannel.Global, ___m_chatbox.Text)
            )
                return true;

            ChatState.NotifyGpsBlocked();
            return false;
        }
    }

    [HarmonyPatch]
    private static class HudGps
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method("Sandbox.Game.Gui.MyGuiScreenChat:OnInputFieldActivated");

        private static bool Prefix(object __instance, MyGuiControlTextbox __0, out bool __state)
        {
            __state = false;
            if (!Enabled)
                return true;
            var chat = MySession.Static?.ChatSystem;
            if (chat == null || !State.BlocksGps(chat.CurrentChannel, __0.Text, chatCommands: true))
            {
                __state = HudReplyTracking.BeginSubmit(__instance);
                return true;
            }

            ChatState.NotifyGpsBlocked();
            return false;
        }

        private static void Finalizer(bool __state)
        {
            if (__state)
                HudReplyTracking.EndSubmit();
        }
    }
}

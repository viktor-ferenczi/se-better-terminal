using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Physics;
using Sandbox.Game;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Character.Components;
using Sandbox.Game.Gui;
using Sandbox.Game.SessionComponents;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Game.Entity.UseObject;
using VRage.Game.ModAPI;
using VRage.Game.Models;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using VRageRender;
using IMyControllableEntity = VRage.Game.ModAPI.Interfaces.IMyControllableEntity;

namespace ClientPlugin.Comms;

internal static partial class CommsFeature
{
    [HarmonyPatch(typeof(MyGuiScreenGamePlay), nameof(MyGuiScreenGamePlay.HandleUnhandledInput))]
    private static class PlayerInteract
    {
        private static readonly List<MyPhysics.HitInfo> PhysicsHits = new();
        private static MyCharacter highlightedPlayer;
        private static uint highlightedRenderId = uint.MaxValue;

        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions
        )
        {
            var use = AccessTools.Method(
                typeof(IMyControllableEntity),
                nameof(IMyControllableEntity.Use)
            );
            var interact = AccessTools.Method(typeof(PlayerInteract), nameof(Interact));
            foreach (var instruction in instructions)
            {
                // Run at the native Interact call, after the game resolves
                // remaps, contexts, camera handling and button release.
                if (instruction.Calls(use))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = interact;
                }
                yield return instruction;
            }
        }

        private static void Interact(IMyControllableEntity controlled)
        {
            if (!TryOpenDirectMessage(controlled))
                controlled.Use();
        }

        private static bool TryOpenDirectMessage(IMyControllableEntity controlled)
        {
            var quickChat = SideChatEnabled;
            var input = MyInput.Static;
            // Native Interact runs on release. Both keys in a chord can come
            // up in the same frame, so include the prior modifier state.
            if (
                quickChat
                && (
                    input.IsAnyShiftKeyPressed()
                    || input.WasKeyPress(MyKeys.Shift)
                    || input.WasKeyPress(MyKeys.LeftShift)
                    || input.WasKeyPress(MyKeys.RightShift)
                    || input.IsAnyAltKeyPressed()
                    || input.WasKeyPress(MyKeys.Alt)
                    || input.WasKeyPress(MyKeys.LeftAlt)
                    || input.WasKeyPress(MyKeys.RightAlt)
                )
            )
                return false;

            var target = FindTarget(controlled);
            if (target == null || !(controlled is MyCharacter character))
                return false;

            var recipient = target.GetPlayerIdentityId();
            var control =
                input.IsAnyCtrlKeyPressed()
                || input.WasKeyPress(MyKeys.Control)
                || input.WasKeyPress(MyKeys.LeftControl)
                || input.WasKeyPress(MyKeys.RightControl);
            if (quickChat && !control)
                OpenSideChat(recipient);
            else if (
                !OpenTerminalComms(
                    character,
                    ChatChannel.Private,
                    recipient,
                    selectStockWhisper: true
                )
            )
                return false;

            ClearHighlight();
            return true;
        }

        private static MyCharacter FindTarget(IMyControllableEntity controlled)
        {
            var session = MySession.Static;
            if (
                !Enabled
                || !State.Options.DirectMessageWithInteract
                || !CanOpenChat()
                || !(MyScreenManager.GetScreenWithFocus() is MyGuiScreenGamePlay)
                || session.IsUnloading
                || MyMultiplayer.Static?.IsTextChatAvailable != true
                || !(controlled is MyCharacter character)
                || character.IsDead
                || character.IsOnLadder
                || character.UsingEntity != null
                || !ReferenceEquals(character, session.LocalCharacter)
                || session.IsCameraUserControlledSpectator()
                || MySector.MainCamera == null
            )
                return null;

            // Use the game's interaction range and camera ray at the local
            // character's head plane. The first solid hit occludes the player.
            var head = character.GetHeadMatrix(includeY: false);
            var camera = MySector.MainCamera.WorldMatrix;
            var forward = camera.Forward;
            var from = MyUtils.LinePlaneIntersection(
                head.Translation - head.Forward * 0.3,
                forward,
                camera.Translation,
                forward
            );
            var line = new LineD(from, from + forward * MyConstants.DEFAULT_INTERACTIVE_DISTANCE);
            MyPhysics.CastRay(line.From, line.To, PhysicsHits);
            MyCharacter target = null;
            var closest = line.Length;
            var players = session.Players;
            var use = character.GetDetectorComponent()?.UseObject;
            var nearestFraction = float.PositiveInfinity;
            foreach (var physicsHit in PhysicsHits)
            {
                var hit = physicsHit.HkHitInfo;
                if (hit.HitFraction >= nearestFraction)
                    continue;
                var entity = hit.GetHitEntity();
                if (ReferenceEquals(entity?.GetTopMostParent(), character))
                    continue;
                nearestFraction = hit.HitFraction;
                closest = line.Length * nearestFraction;
                target = use == null ? entity as MyCharacter : null;
            }
            PhysicsHits.Clear();

            foreach (var online in players.GetOnlinePlayers())
            {
                // Cockpits disable the pilot's body in Havok. Test the native
                // animated character geometry up to the first solid hit.
                var pilot = online.Character;
                if (
                    pilot == null
                    || !pilot.IsSitting
                    || pilot.IsDead
                    || pilot.MarkedForClose
                    || !pilot.Render.Visible
                    || (use != null && !ReferenceEquals(use.Owner, pilot.UsingEntity))
                    || !pilot.GetIntersectionWithLine(
                        ref line,
                        out MyIntersectionResultLineTriangleEx? intersection
                    )
                )
                    continue;
                var distance = Vector3D.Distance(
                    line.From,
                    intersection.Value.IntersectionPointInWorldSpace
                );
                if (distance < closest)
                {
                    closest = distance;
                    target = pilot;
                }
            }
            if (target == null || target.IsDead || target.MarkedForClose || !target.Render.Visible)
                return null;

            var recipient = target.GetPlayerIdentityId();
            if (
                recipient == 0
                || recipient == State.OwnIdentity
                || players.IdentityIsNpc(recipient)
                || !players.TryGetPlayerId(recipient, out var id)
                || id.SerialId != 0
                || !players.TryGetPlayerById(id, out var player)
                || !ReferenceEquals(player.Character, target)
                || !State.CanSideWhisper(recipient)
            )
                return null;

            return target;
        }

        internal static void UpdateHighlight()
        {
            var session = MySession.Static;
            var target = MyHud.IsVisible ? FindTarget(session?.ControlledEntity) : null;
            var renderId = (target as IMyUseObject)?.RenderObjectID ?? uint.MaxValue;
            var highlightSystem = session?.GetComponent<MyHighlightSystem>();
            if (
                renderId == uint.MaxValue
                || highlightSystem == null
                || highlightSystem.IsHighlighted(target.EntityId)
            )
            {
                ClearHighlight();
                return;
            }

            if (ReferenceEquals(highlightedPlayer, target) && highlightedRenderId == renderId)
                return;

            ClearHighlight();
            highlightedPlayer = target;
            highlightedRenderId = renderId;
            var environment = MySector.EnvironmentDefinition;
            // Use the same whole-model contour as Keen's native interaction
            // highlight, without changing the HUD's existing selected object.
            MyRenderProxy.UpdateModelHighlight(
                renderId,
                null,
                null,
                environment.ContourHighlightColor,
                environment.ContourHighlightThickness,
                environment.HighlightPulseInSeconds
            );
        }

        internal static void ClearHighlight()
        {
            if (highlightedPlayer == null)
                return;

            // A native interaction (for example a corpse) or a scripted
            // highlight can take over the same character before we clear it.
            var native = MyHud.SelectedObjectHighlight;
            var scripted = MySession.Static?.GetComponent<MyHighlightSystem>();
            if (
                !(native.Visible && native.VisibleRenderID == highlightedRenderId)
                && scripted?.IsHighlighted(highlightedPlayer.EntityId) != true
            )
                MyRenderProxy.UpdateModelHighlight(highlightedRenderId, null, null, null);

            highlightedPlayer = null;
            highlightedRenderId = uint.MaxValue;
        }

        [HarmonyPatch(typeof(MySession), nameof(MySession.Unload))]
        private static class SessionUnload
        {
            private static void Prefix() => ClearHighlight();
        }
    }
}

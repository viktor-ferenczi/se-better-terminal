using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using Sandbox.Engine.Physics;
using Sandbox.Game;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Game.Models;
using VRage.ModAPI;
using VRage.Utils;
using VRageMath;
using IMyControllableEntity = VRage.Game.ModAPI.Interfaces.IMyControllableEntity;

namespace ClientPlugin.Comms;

internal static partial class CommsFeature
{
    [HarmonyPatch(typeof(MyGuiScreenGamePlay), nameof(MyGuiScreenGamePlay.HandleUnhandledInput))]
    private static class PlayerInteract
    {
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
            if (
                State?.Options.DirectMessageWithInteract != true
                || !CanOpenChat()
                || !(MyScreenManager.GetScreenWithFocus() is MyGuiScreenGamePlay)
                || !(controlled is MyCharacter character)
                || character.IsDead
                || character.IsOnLadder
                || character.UsingEntity != null
                || !ReferenceEquals(character, MySession.Static.LocalCharacter)
                || MySession.Static.IsCameraUserControlledSpectator()
                || MySector.MainCamera == null
            )
                return false;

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
            var hit = MyPhysics
                .CastRay_AllHits(line.From, line.To)
                .Select(value => (IHitInfo)value)
                .Where(value => !ReferenceEquals(value.HitEntity?.GetTopMostParent(), character))
                .OrderBy(value => value.Fraction)
                .FirstOrDefault();
            var players = MySession.Static.Players;
            var use = character.GetDetectorComponent()?.UseObject;
            var target = use == null ? hit?.HitEntity as MyCharacter : null;
            var closest = hit == null ? line.Length : line.Length * hit.Fraction;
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
            if (target == null || target.IsDead)
                return false;

            var recipient = target.GetPlayerIdentityId();
            if (
                recipient == 0
                || recipient == State.OwnIdentity
                || players.IdentityIsNpc(recipient)
                || !players.TryGetPlayerId(recipient, out var id)
                || id.SerialId != 0
                || !players.TryGetPlayerById(id, out var player)
                || !ReferenceEquals(player.Character, target)
                || !State.CanSend(ChatChannel.Private, recipient)
            )
                return false;

            MyGuiScreenTerminal.Show(MyTerminalPageEnum.Comms, character, character);
            if (
                !(MyGuiScreenGamePlay.ActiveGameplayScreen is MyGuiScreenTerminal terminal)
                || MyGuiScreenTerminal.GetCurrentScreen() != MyTerminalPageEnum.Comms
                || !TerminalPage.Pages.TryGetValue(terminal, out var page)
            )
                return false;

            page.Select(ChatChannel.Private, recipient);
            return true;
        }
    }
}

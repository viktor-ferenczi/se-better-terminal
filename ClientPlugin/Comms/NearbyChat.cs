using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Gui;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Comms;

internal sealed partial class ChatState
{
    internal const int NearbyRadiusMetres = 1000;

    internal bool NearbyAvailable =>
        MyMultiplayer.Static != null
        && CanSend(ChatChannel.Global, 0)
        && TryPosition(session.ControlledEntity?.Entity ?? session.LocalCharacter, out _);

    private static bool TryPosition(MyEntity entity, out Vector3D position)
    {
        position = default;
        if (
            entity == null
            || entity.Closed
            || entity.MarkedForClose
            || !entity.InScene
            || entity is MyCharacter { IsDead: true }
            || entity.PositionComp == null
        )
            return false;
        position = entity.PositionComp.GetPosition();
        return position.IsValid();
    }

    // Players a Nearby message would reach now, in the online list's order.
    internal long[] NearbyPlayers() =>
        NearbyAvailable
        && TryPosition(session.ControlledEntity?.Entity ?? session.LocalCharacter, out var origin)
            ? NearbyRecipients(origin).ToArray()
            : Array.Empty<long>();

    private HashSet<long> NearbyRecipients(Vector3D origin)
    {
        var recipients = new HashSet<long>();
        foreach (var candidate in session.Players.GetOnlinePlayers())
        {
            if (
                candidate.Identity?.IdentityId is not long identity
                || RemotePlayer(identity) != candidate
            )
                continue;
            var entity = candidate.Controller.ControlledEntity?.Entity ?? candidate.Character;
            if (
                TryPosition(entity, out var position)
                && Vector3D.DistanceSquared(origin, position)
                    <= NearbyRadiusMetres * NearbyRadiusMetres
            )
                recipients.Add(identity);
        }
        return recipients;
    }

    internal bool SendNearby(string text, out string error)
    {
        error = null;
        var connection = MyMultiplayer.Static;
        if (
            !NearbyAvailable
            || !TryPosition(
                session.ControlledEntity?.Entity ?? session.LocalCharacter,
                out var origin
            )
        )
        {
            error = "Nearby needs multiplayer and a known local position.";
            return false;
        }
        var recipients = NearbyRecipients(origin);
        if (recipients.Count == 0)
        {
            error = "No online players with known positions within 1 km.";
            return false;
        }

        var submitted = 0;
        foreach (var target in recipients)
        {
            if (connection != MyMultiplayer.Static || RemotePlayer(target) == null)
                continue;
            try
            {
                if (Send(ChatChannel.Private, target, text, out _, chatCommands: false))
                    submitted++;
            }
            catch (Exception exception)
            {
                MyLog.Default.Warning(
                    $"Better Chat: Nearby whisper dispatch failed ({exception.GetType().Name})."
                );
            }
        }

        if (submitted == 0)
        {
            error = "No Nearby whispers were submitted.";
            return false;
        }

        // The native echoes belong to their separate Direct conversations.
        // Only this single local row represents the batch in Nearby.
        AddNearby(OwnIdentity, PlayerName(OwnIdentity), text);
        if (submitted < recipients.Count)
        {
            var warning = $"Nearby submitted {submitted} of {recipients.Count} whispers.";
            MyHud.Notifications.Add(new MyHudNotification(MyStringId.GetOrCompute(warning)));
        }
        return true;
    }
}

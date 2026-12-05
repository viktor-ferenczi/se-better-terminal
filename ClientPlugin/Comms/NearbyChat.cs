using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.GameSystems;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin.Comms;

internal sealed partial class ChatState
{
    internal const int NearbyRadiusMetres = 200;
    internal const string NearbyNeeds = "Nearby needs multiplayer and a known local position.";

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

    private HashSet<long> reach = new();
    private int reachFrame = int.MinValue;

    // Quick Chat whispers reach players within 200 m and players in radio
    // contact, as far as this client knows their positions and antennas.
    // The radio walk is not free, so the answer is kept for half a second.
    private HashSet<long> Reach()
    {
        var frame = MySession.Static?.GameplayFrameCounter ?? 0;
        if (frame - reachFrame is >= 0 and < 30)
            return reach;
        reachFrame = frame;
        reach =
            NearbyAvailable
            && TryPosition(
                session.ControlledEntity?.Entity ?? session.LocalCharacter,
                out var origin
            )
                ? NearbyRecipients(origin)
                : new HashSet<long>();
        return reach;
    }

    // In the online list's order.
    internal long[] NearbyPlayers() => Reach().ToArray();

    internal bool CanSideWhisper(long identity) =>
        CanSend(ChatChannel.Private, identity) && Reach().Contains(identity);

    private HashSet<long> NearbyRecipients(Vector3D origin)
    {
        var recipients = new HashSet<long>();
        var radio =
            session.LocalCharacter is { } own && MyAntennaSystem.Static is { } antennas
                ? antennas.GetAllReachableReceivers(own, OwnIdentity, new HashSet<MyDataReceiver>())
                : null;
        foreach (var candidate in session.Players.GetOnlinePlayers())
        {
            if (
                candidate.Identity?.IdentityId is not long identity
                || RemotePlayer(identity) != candidate
            )
                continue;
            var entity = candidate.Controller.ControlledEntity?.Entity ?? candidate.Character;
            var close =
                TryPosition(entity, out var position)
                && Vector3D.DistanceSquared(origin, position)
                    <= NearbyRadiusMetres * NearbyRadiusMetres;
            if (
                close
                || candidate.Character?.RadioReceiver is { } receiver
                    && radio?.Contains(receiver) == true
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
            error = NearbyNeeds;
            return false;
        }
        var recipients = NearbyRecipients(origin);
        if (recipients.Count == 0)
        {
            error = "No players within 200 m or in radio contact.";
            return false;
        }

        var submitted = 0;
        foreach (var target in recipients)
        {
            if (connection != MyMultiplayer.Static || RemotePlayer(target) == null)
                continue;
            try
            {
                if (
                    Send(
                        ChatChannel.Private,
                        target,
                        text,
                        out _,
                        chatCommands: false,
                        noteCommand: false
                    )
                )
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

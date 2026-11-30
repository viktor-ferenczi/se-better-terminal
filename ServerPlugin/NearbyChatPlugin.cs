using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.GameServices;
using VRage.Network;
using VRage.Plugins;
using VRageMath;

namespace BetterTerminal.Nearby;

public sealed class NearbyChatPlugin : IPlugin
{
    private sealed class Peer
    {
        internal DateTime AvailableUntil;
        internal DateTime NextSend;
    }

    // The stock scripted-chat event broadcasts before filtering on the client.
    // Use the native endpoint-addressed chat event for unmodified recipients.
    private static readonly Action<ChatMsg> SendStock = typeof(MyMultiplayerBase)
        .GetMethod("OnChatMessageReceived_ToPlayer", BindingFlags.Static | BindingFlags.NonPublic)
        ?.CreateDelegate<Action<ChatMsg>>();

    private readonly Dictionary<ulong, Peer> peers = new();
    private MyDedicatedServerBase server;
    private MySession session;
    private IMyMultiplayer modApi;
    private DateTime nextCleanup;

    public void Init(object gameInstance) { }

    public void Update()
    {
        var current = MyMultiplayer.Static as MyDedicatedServerBase;
        var world = MySession.Static;
        if (current != server || world != session)
        {
            Dispose();
            server = current;
            session = world;
        }

        if (server == null || session == null || SendStock == null)
            return;
        if (modApi == null && MyAPIGateway.Multiplayer is { } api)
        {
            api.RegisterSecureMessageHandler(NearbyPacket.Channel, Receive);
            modApi = api;
        }

        var now = DateTime.UtcNow;
        if (now >= nextCleanup)
        {
            nextCleanup = now.AddMinutes(1);
            foreach (
                var account in peers
                    .Where(item => item.Value.AvailableUntil < now)
                    .Select(item => item.Key)
                    .ToArray()
            )
                peers.Remove(account);
        }
    }

    public void Dispose()
    {
        modApi?.UnregisterSecureMessageHandler(NearbyPacket.Channel, Receive);
        modApi = null;
        server = null;
        session = null;
        peers.Clear();
    }

    private void Receive(ushort channel, byte[] data, ulong account, bool fromServer)
    {
        if (fromServer || account == 0 || server == null || MySession.Static != session)
            return;
        if (!NearbyPacket.TryRead(data, out var operation, out var text, out _, out _))
            return;
        var identity = session.Players.TryGetIdentityId(account);
        var player = session
            .Players.GetOnlinePlayers()
            .FirstOrDefault(candidate =>
                candidate.Id.SteamId == account && candidate.Identity?.IdentityId == identity
            );
        if (player == null || identity == 0)
            return;

        var now = DateTime.UtcNow;
        if (operation == NearbyOperation.Hello)
        {
            if (!peers.TryGetValue(account, out var registration))
                peers.Add(account, registration = new Peer());
            registration.AvailableUntil = now.AddSeconds(NearbyPacket.LeaseSeconds);
            modApi.SendMessageTo(channel, NearbyPacket.Pack(NearbyOperation.Available), account);
            return;
        }
        if (operation == NearbyOperation.Leave)
        {
            if (peers.TryGetValue(account, out var registration))
                registration.AvailableUntil = DateTime.MinValue;
            return;
        }
        if (
            operation != NearbyOperation.Send
            || !peers.TryGetValue(account, out var sender)
            || sender.AvailableUntil <= now
            || sender.NextSend > now
            || !TryPosition(player, out var origin)
        )
            return;

        sender.NextSend = now.AddSeconds(1);
        var name = player.PlatformDisplayName;
        if (string.IsNullOrWhiteSpace(name))
            name = player.Identity.DisplayName;
        if (string.IsNullOrWhiteSpace(name) || name.Length > NearbyPacket.TextLimit)
            return;
        var payload = NearbyPacket.Pack(NearbyOperation.Message, text, identity, name);
        var service = server.GetMemberServiceName(account);
        foreach (var recipient in session.Players.GetOnlinePlayers())
        {
            var recipientAccount = recipient.Id.SteamId;
            if (
                recipientAccount == 0
                || recipient.Id.SerialId != 0
                || !TryPosition(recipient, out var position)
                || !(
                    Vector3D.DistanceSquared(origin, position)
                    <= NearbyPacket.RadiusMetres * NearbyPacket.RadiusMetres
                )
            )
                continue;
            if (
                recipientAccount != account
                && (
                    MyMultiplayerBase.PlayersMutedInChat?.TryGetValue(
                        recipientAccount,
                        out var muted
                    ) == true
                        && muted.Contains(account)
                    || player.Identity.BlockList?.Contains(recipientAccount) == true
                    || recipient.Identity.BlockList?.Contains(account) == true
                    || server.GetMemberServiceName(recipientAccount) != service
                )
            )
                continue;

            if (peers.TryGetValue(recipientAccount, out var peer) && peer.AvailableUntil > now)
                modApi.SendMessageTo(channel, payload, recipientAccount);
            else
                MyMultiplayer.RaiseStaticEvent(
                    (IMyEventOwner _) => SendStock,
                    new ChatMsg
                    {
                        Author = server.ServerId,
                        Channel = (byte)ChatChannel.GlobalScripted,
                        TargetId = recipient.Identity.IdentityId,
                        CustomData = new ChatMessageCustomData($"[Nearby] {name}"),
                        Text = text,
                    },
                    new EndpointId(recipientAccount)
                );
        }
    }

    private static bool TryPosition(MyPlayer player, out Vector3D position)
    {
        var entity = player.Controller?.ControlledEntity?.Entity ?? player.Character;
        position = entity?.PositionComp.GetPosition() ?? default;
        return player.Character != null && !player.Character.IsDead && entity != null;
    }
}

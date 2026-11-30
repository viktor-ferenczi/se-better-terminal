using System;
using BetterTerminal.Nearby;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace ClientPlugin.Comms;

internal sealed class NearbyChat
{
    private readonly ChatState state;
    private IMyMultiplayer api;
    private MyMultiplayerBase server;
    private SideChatSession session;
    private DateTime availableUntil;
    private DateTime nextHello;
    private DateTime nextSend;

    internal NearbyChat(ChatState state) => this.state = state;

    internal bool Available =>
        server != null
        && server == MyMultiplayer.Static
        && session == state.SideChat
        && DateTime.UtcNow < availableUntil;

    internal void Update()
    {
        var current = MyMultiplayer.Static;
        if (server != current || session != state.SideChat)
            Reset();

        if (current == null || current.IsServer || MySession.Static?.LocalHumanPlayer == null)
            return;
        if (api == null && MyAPIGateway.Multiplayer is { } multiplayer)
        {
            api = multiplayer;
            server = current;
            session = state.SideChat;
            api.RegisterSecureMessageHandler(NearbyPacket.Channel, Receive);
        }

        var now = DateTime.UtcNow;
        if (now >= nextHello && api != null)
        {
            nextHello = now.AddSeconds(10);
            api.SendMessageToServer(NearbyPacket.Channel, NearbyPacket.Pack(NearbyOperation.Hello));
        }
    }

    internal void Reset()
    {
        if (api != null)
        {
            if (Available)
                api.SendMessageToServer(
                    NearbyPacket.Channel,
                    NearbyPacket.Pack(NearbyOperation.Leave)
                );
            api.UnregisterSecureMessageHandler(NearbyPacket.Channel, Receive);
        }
        api = null;
        server = null;
        session = null;
        availableUntil = nextHello = nextSend = DateTime.MinValue;
    }

    internal bool Send(string text, out string error)
    {
        error = null;
        if (!Available || !state.CanSend(ChatChannel.Global, 0))
        {
            error = "Nearby is unavailable on this server.";
            return false;
        }
        var now = DateTime.UtcNow;
        if (now < nextSend)
        {
            error = "Wait a moment before sending another Nearby message.";
            return false;
        }

        if (
            !api.SendMessageToServer(
                NearbyPacket.Channel,
                NearbyPacket.Pack(NearbyOperation.Send, text)
            )
        )
        {
            error = "Nearby message could not be sent.";
            return false;
        }

        nextSend = now.AddSeconds(1);
        return true;
    }

    private void Receive(ushort channel, byte[] data, ulong senderAccount, bool fromServer)
    {
        if (
            !fromServer
            || server == null
            || server != MyMultiplayer.Static
            || senderAccount != server.ServerId
            || session != state.SideChat
            || !NearbyPacket.TryRead(
                data,
                out var operation,
                out var text,
                out var sender,
                out var name
            )
        )
            return;
        if (operation == NearbyOperation.Available)
            availableUntil = DateTime.UtcNow.AddSeconds(NearbyPacket.LeaseSeconds);
        else if (operation == NearbyOperation.Message)
        {
            state.AddNearby(sender, name, text);
            if (MyScreenManager.GetScreenWithFocus() is MyGuiScreenGamePlay)
                MyHud.Chat.ShowMessage($"[Nearby] {name}", text);
        }
    }
}

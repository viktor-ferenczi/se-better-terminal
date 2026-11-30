using System;
using System.IO;
using System.Text;

namespace BetterTerminal.Nearby;

internal enum NearbyOperation : byte
{
    Hello,
    Available,
    Send,
    Message,
    Leave,
}

internal static class NearbyPacket
{
    internal const ushort Channel = 53971;
    internal const int RadiusMetres = 1000;
    internal const int TextLimit = 200;
    internal const int LeaseSeconds = 30;
    private const uint Signature = 0x014E5442; // BTN, protocol 1
    private const int HeaderSize = 5;
    private const int PacketLimit = HeaderSize + sizeof(long) + 2 * (TextLimit * 3 + 2);
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    internal static byte[] Pack(
        NearbyOperation operation,
        string text = null,
        long sender = 0,
        string name = null
    )
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Signature);
        writer.Write((byte)operation);
        if (operation == NearbyOperation.Message)
        {
            writer.Write(sender);
            writer.Write(name);
        }
        if (text != null)
            writer.Write(text);
        writer.Flush();
        return stream.ToArray();
    }

    internal static bool TryRead(
        byte[] data,
        out NearbyOperation operation,
        out string text,
        out long sender,
        out string name
    )
    {
        operation = default;
        text = name = null;
        sender = 0;
        if (data == null || data.Length < HeaderSize || data.Length > PacketLimit)
            return false;
        try
        {
            using var stream = new MemoryStream(data);
            using var reader = new BinaryReader(stream, Utf8);
            if (reader.ReadUInt32() != Signature)
                return false;
            operation = (NearbyOperation)reader.ReadByte();
            switch (operation)
            {
                case NearbyOperation.Hello:
                case NearbyOperation.Available:
                case NearbyOperation.Leave:
                    break;
                case NearbyOperation.Message:
                    sender = reader.ReadInt64();
                    name = reader.ReadString();
                    if (sender == 0 || string.IsNullOrWhiteSpace(name) || name.Length > TextLimit)
                        return false;
                    goto case NearbyOperation.Send;
                case NearbyOperation.Send:
                    text = reader.ReadString();
                    if (string.IsNullOrWhiteSpace(text) || text.Length > TextLimit)
                        return false;
                    break;
                default:
                    return false;
            }
            return stream.Position == stream.Length;
        }
        catch (IOException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}

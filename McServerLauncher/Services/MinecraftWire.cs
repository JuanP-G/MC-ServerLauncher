using System.Text;

namespace McServerLauncher.Services;

/// <summary>
/// The pieces of Minecraft's packet format the app speaks: VarInts, strings and length-framed packets.
/// </summary>
/// <remarks>
/// Writing is the same for everyone. Reading here throws on anything malformed, which is what the
/// status ping wants; <see cref="WakeOnDemandListener"/> reads what strangers send and answers a bad
/// packet with "nothing" instead, so it keeps its own readers.
/// </remarks>
internal static class MinecraftWire
{
    internal static async Task WritePacketAsync(Stream stream, byte[] payload, CancellationToken ct)
    {
        var framed = new MemoryStream();
        WriteVarInt(framed, payload.Length);
        framed.Write(payload);
        await stream.WriteAsync(framed.ToArray(), ct);
    }

    // The protocol frames a packet's length in three bytes at most (2^21). A server claiming more is
    // not a Minecraft server, and its number must not decide how much memory is allocated.
    private const int MaxPacketBytes = 1 << 21;

    internal static async Task<byte[]> ReadPacketAsync(Stream stream, CancellationToken ct)
    {
        var length = await ReadVarIntAsync(stream, ct);
        if (length is < 0 or > MaxPacketBytes) throw new InvalidDataException("packet length");
        var buffer = new byte[length];
        await stream.ReadExactlyAsync(buffer, ct);
        return buffer;
    }

    internal static void WriteVarInt(Stream stream, int value)
    {
        var v = (uint)value;
        do
        {
            var b = (byte)(v & 0x7f);
            v >>= 7;
            if (v != 0) b |= 0x80;
            stream.WriteByte(b);
        } while (v != 0);
    }

    internal static int ReadVarInt(Stream stream)
    {
        int value = 0, shift = 0;
        while (true)
        {
            var b = stream.ReadByte();
            if (b < 0) throw new EndOfStreamException();
            value |= (b & 0x7f) << shift;
            if ((b & 0x80) == 0) return value;
            shift += 7;
            if (shift > 35) throw new InvalidDataException("varint");
        }
    }

    private static async Task<int> ReadVarIntAsync(Stream stream, CancellationToken ct)
    {
        int value = 0, shift = 0;
        var one = new byte[1];
        while (true)
        {
            await stream.ReadExactlyAsync(one, ct);
            value |= (one[0] & 0x7f) << shift;
            if ((one[0] & 0x80) == 0) return value;
            shift += 7;
            if (shift > 35) throw new InvalidDataException("varint");
        }
    }

    internal static void WriteString(Stream stream, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        WriteVarInt(stream, bytes.Length);
        stream.Write(bytes);
    }

    /// <summary>A string from a packet already read whole: its length cannot be more than is left.</summary>
    /// <remarks>
    /// The packet is capped at 2 MiB, but the length inside it is the server's word, and a hostile one
    /// could declare two gigabytes and have them allocated before the first byte was missed.
    /// </remarks>
    internal static string ReadString(Stream stream)
    {
        var length = ReadVarInt(stream);
        if (length < 0 || length > stream.Length - stream.Position)
            throw new InvalidDataException("string length");
        var buffer = new byte[length];
        stream.ReadExactly(buffer);
        return Encoding.UTF8.GetString(buffer);
    }
}

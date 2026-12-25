using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace McServerLauncher.Tests;

/// <summary>
/// A minimal NBT writer: just enough to build, byte by byte, the files Minecraft writes.
/// </summary>
internal static class TestNbt
{
    /// <summary>A named tag: its type, name, and payload bytes.</summary>
    public sealed record Tag(byte Type, string Name, byte[] Payload);

    public static byte[] Str(string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        return new[] { (byte)(bytes.Length >> 8), (byte)bytes.Length }.Concat(bytes).ToArray();
    }

    public static Tag Long(string name, long value)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(b, value);
        return new Tag(4, name, b);
    }

    public static Tag Int(string name, int value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, value);
        return new Tag(3, name, b);
    }

    public static Tag Text(string name, string value) => new(8, name, Str(value));

    public static Tag IntList(string name, params int[] values)
    {
        var b = new List<byte> { 3 };
        var n = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(n, values.Length);
        b.AddRange(n);
        foreach (var v in values)
        {
            BinaryPrimitives.WriteInt32BigEndian(n, v);
            b.AddRange(n);
        }
        return new Tag(9, name, b.ToArray());
    }

    public static Tag Compound(string name, params Tag[] children)
    {
        var b = new List<byte>();
        foreach (var c in children)
        {
            b.Add(c.Type);
            b.AddRange(Str(c.Name));
            b.AddRange(c.Payload);
        }
        b.Add(0);
        return new Tag(10, name, b.ToArray());
    }

    public static byte[] Gzip(Tag root)
    {
        var raw = new List<byte> { root.Type };
        raw.AddRange(Str(root.Name));
        raw.AddRange(root.Payload);

        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            gz.Write(raw.ToArray());
        return ms.ToArray();
    }

    public static Tag Byte(string name, sbyte value) => new(1, name, [(byte)value]);

    public static Tag Doubles(string name, params double[] values)
    {
        var b = new byte[5 + values.Length * 8];
        b[0] = 6;
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(1), values.Length);
        for (var i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteDoubleBigEndian(b.AsSpan(5 + i * 8), values[i]);
        return new Tag(9, name, b);
    }

    public static Tag Texts(string name, params string[] values)
    {
        var count = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(count, values.Length);
        return new Tag(9, name, [8, .. count, .. values.SelectMany(Str)]);
    }

    /// <summary>A list of nameless compounds, as an inventory is.</summary>
    public static Tag Compounds(string name, params Tag[] values)
    {
        var count = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(count, values.Length);
        return new Tag(9, name, [10, .. count, .. values.SelectMany(v => v.Payload)]);
    }

    /// <summary>An identifier as Minecraft writes it: four ints.</summary>
    public static Tag Uuid(string name, Guid id) => new(11, name, [0, 0, 0, 4, .. id.ToByteArray(bigEndian: true)]);
}

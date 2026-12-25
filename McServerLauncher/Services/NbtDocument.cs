using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace McServerLauncher.Services;

/// <summary>One value of an <see cref="NbtDocument"/>: its type and the bytes it is written with.</summary>
internal readonly record struct NbtTag(byte Type, ReadOnlyMemory<byte> Payload)
{
    /// <summary>A byte, short, int or long as a number; null for anything else.</summary>
    /// <remarks>Minecraft has changed the width of a field more than once and means the same by it.</remarks>
    public long? Number => Type switch
    {
        NbtDocument.Byte => (sbyte)Payload.Span[0],
        NbtDocument.Short => BinaryPrimitives.ReadInt16BigEndian(Payload.Span),
        NbtDocument.Int => BinaryPrimitives.ReadInt32BigEndian(Payload.Span),
        NbtDocument.Long => BinaryPrimitives.ReadInt64BigEndian(Payload.Span),
        _ => null
    };

    public string? Text => Type == NbtDocument.String ? Encoding.UTF8.GetString(Payload.Span[2..]) : null;

    /// <summary>The identifier four ints spell, which is how Minecraft writes one since 1.16.</summary>
    public Guid? Uuid => Type == NbtDocument.IntArray && Payload.Length == 4 + 16
        ? new Guid(Payload.Span[4..], bigEndian: true)
        : null;

    /// <summary>The texts of a list of texts; empty for anything else.</summary>
    public IReadOnlyList<string> Texts
    {
        get
        {
            var found = new List<string>();
            var span = Payload.Span;
            if (Type != NbtDocument.List || span[0] != NbtDocument.String) return found;

            for (var at = 5; at < span.Length;)
            {
                var length = BinaryPrimitives.ReadUInt16BigEndian(span[at..]);
                found.Add(Encoding.UTF8.GetString(span.Slice(at + 2, length)));
                at += 2 + length;
            }
            return found;
        }
    }
}

/// <summary>
/// A gzipped NBT file read whole into memory, to look up several values and to take a piece out of it
/// exactly as it is written.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="NbtReader"/> finds one number in a file of any size without keeping it. A single-player
/// world needs more: a dozen fields of its <c>level.dat</c>, and the player inside it as the very bytes
/// the game wrote, so that moving it to a file of its own cannot lose what this app does not know.
/// </para>
/// <para>
/// Every length is checked against what is left of the file, and nesting is bounded, so a damaged file
/// is "not readable" and never a crash or a request for gigabytes.
/// </para>
/// </remarks>
internal sealed class NbtDocument
{
    internal const byte End = 0, Byte = 1, Short = 2, Int = 3, Long = 4, Float = 5, Double = 6,
        ByteArray = 7, String = 8, List = 9, Compound = 10, IntArray = 11, LongArray = 12;

    /// <summary>Far above any real <c>level.dat</c> or player file, heavily modded ones included.</summary>
    private const int MaxBytes = 64 * 1024 * 1024;

    /// <summary>Deeper than Minecraft itself accepts is not something it wrote.</summary>
    private const int MaxDepth = 512;

    private readonly byte[] _data;
    private readonly int _root;

    private NbtDocument(byte[] data, int root)
    {
        _data = data;
        _root = root;
    }

    /// <summary>Reads a gzipped NBT stream, or returns null when it is not a whole, valid one.</summary>
    public static NbtDocument? Read(Stream gzipped)
    {
        try
        {
            using var gz = new GZipStream(gzipped, CompressionMode.Decompress, leaveOpen: true);
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = gz.Read(buffer)) > 0)
            {
                if (memory.Length + read > MaxBytes) return null;
                memory.Write(buffer, 0, read);
            }

            var data = memory.ToArray();
            if (data.Length < 4 || data[0] != Compound) return null;
            var root = 3 + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(1));

            // Walked to the end once: what is looked up afterwards is known to be inside the file.
            Skip(data, root, Compound, 0);
            return new NbtDocument(data, root);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The value at <paramref name="path"/>, compound names from the root, or null.</summary>
    public NbtTag? Find(params ReadOnlySpan<string> path)
    {
        var at = _root;
        for (var depth = 0; depth < path.Length; depth++)
        {
            if (Child(at, path[depth]) is not { } child) return null;
            if (depth == path.Length - 1)
                return new NbtTag(child.Type, _data.AsMemory(child.At, Skip(_data, child.At, child.Type, 0) - child.At));
            if (child.Type != Compound) return null;
            at = child.At;
        }
        return null;
    }

    /// <summary>
    /// The whole file, not compressed, without the value <paramref name="name"/> of the compound
    /// <paramref name="parent"/>. Everything else is byte for byte what it was.
    /// </summary>
    public byte[] Without(string parent, string name)
    {
        if (Child(_root, parent) is not { Type: Compound } within || Child(within.At, name) is not { } gone)
            return _data;
        var end = Skip(_data, gone.At, gone.Type, 0);
        return [.. _data.AsSpan(0, gone.Start), .. _data.AsSpan(end)];
    }

    /// <summary>A value of the compound at <paramref name="at"/>: where its name starts and where it does.</summary>
    private (byte Type, int Start, int At)? Child(int at, string wanted)
    {
        while (_data[at] is var type && type != End)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(at + 1));
            var payload = at + 3 + length;
            // Java's "modified UTF-8" only differs for NUL and past the BMP, which no key here uses.
            if (Encoding.UTF8.GetString(_data, at + 3, length) == wanted) return (type, at, payload);
            at = Skip(_data, payload, type, 0);
        }
        return null;
    }

    /// <summary>Where the value that starts at <paramref name="at"/> ends.</summary>
    private static int Skip(byte[] data, int at, byte type, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("NBT nested too deep");

        switch (type)
        {
            case Byte: return Advance(data, at, 1);
            case Short: return Advance(data, at, 2);
            case Int: case Float: return Advance(data, at, 4);
            case Long: case Double: return Advance(data, at, 8);
            case ByteArray: return Advance(data, at + 4, Length(data, at));
            case IntArray: return Advance(data, at + 4, Length(data, at) * 4L);
            case LongArray: return Advance(data, at + 4, Length(data, at) * 8L);
            case String: return Advance(data, at + 2, BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at)));
            case List:
                {
                    var element = data[at];
                    var count = Length(data, at + 1);
                    at += 5;
                    // A list of nothing is how an empty one is written; one that claims elements would loop.
                    if (element == End && count > 0) throw new InvalidDataException("NBT list without a type");
                    for (var i = 0; i < count; i++) at = Skip(data, at, element, depth + 1);
                    return at;
                }
            case Compound:
                while (data[at] is var inner && inner != End)
                {
                    at = Advance(data, at + 3, BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 1)));
                    at = Skip(data, at, inner, depth + 1);
                }
                return at + 1;
            default:
                throw new InvalidDataException($"Unknown NBT tag {type}");
        }
    }

    private static int Length(byte[] data, int at)
    {
        var n = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));
        return n >= 0 ? n : throw new InvalidDataException("NBT length out of range");
    }

    private static int Advance(byte[] data, int at, long count) =>
        at + count <= data.Length ? (int)(at + count) : throw new InvalidDataException("NBT cut short");
}

using System.Buffers.Binary;
using System.Text;

namespace McServerLauncher.Services;

/// <summary>
/// Reads the seed out of a Bedrock world's <c>level.dat</c>.
/// </summary>
/// <remarks>
/// The same tags as Java's file (<see cref="NbtReader"/>) written another way: not compressed, numbers
/// with their low byte first, and eight bytes in front that give a version and the length of the rest.
/// Like that reader it never throws: a world half written, or laid out in a way not known here, simply
/// has no seed to show.
/// </remarks>
internal static class BedrockLevel
{
    private const string SeedTag = "RandomSeed";
    private const int HeaderLength = 8;
    private const int MaxDepth = 64;

    /// <summary>Hundreds of times a real one, which is some three kilobytes.</summary>
    private const long MaxFileBytes = 8 << 20;

    private const byte TagEnd = 0, TagByte = 1, TagShort = 2, TagInt = 3, TagLong = 4, TagFloat = 5,
        TagDouble = 6, TagByteArray = 7, TagString = 8, TagList = 9, TagCompound = 10, TagIntArray = 11,
        TagLongArray = 12;

    /// <summary>The seed the world was made with, or null when the file does not say or is not Bedrock's.</summary>
    internal static long? ReadSeed(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > MaxFileBytes) return null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[info.Length];
            stream.ReadExactly(bytes);
            return ReadSeed(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static long? ReadSeed(ReadOnlySpan<byte> file)
    {
        // The length in the header is what tells this file from Java's, which is a gzip.
        if (file.Length <= HeaderLength
            || BinaryPrimitives.ReadInt32LittleEndian(file[4..]) != file.Length - HeaderLength)
            return null;

        var reader = new Reader(file[HeaderLength..]);
        if (reader.Byte() != TagCompound) return null;
        reader.Text();

        while (true)
        {
            var type = reader.Byte();
            if (type == TagEnd) return null;
            var isSeed = reader.Text() == SeedTag;
            if (isSeed && type == TagLong) return reader.Long();
            reader.Skip(type, depth: 1);
        }
    }

    /// <summary>Goes through the bytes in order. Running past the end throws, whatever the file claims.</summary>
    private ref struct Reader
    {
        private ReadOnlySpan<byte> _rest;

        internal Reader(ReadOnlySpan<byte> bytes)
        {
            _rest = bytes;
        }

        private ReadOnlySpan<byte> Take(long count)
        {
            if (count < 0 || count > _rest.Length) throw new InvalidDataException("The world's file ends too soon.");
            var taken = _rest[..(int)count];
            _rest = _rest[(int)count..];
            return taken;
        }

        internal byte Byte() => Take(1)[0];
        internal long Long() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
        internal string Text() => Encoding.UTF8.GetString(Take(BinaryPrimitives.ReadUInt16LittleEndian(Take(2))));
        private int Count() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

        internal void Skip(byte type, int depth)
        {
            if (depth > MaxDepth) throw new InvalidDataException("The world's file is nested too deep.");
            switch (type)
            {
                case TagByte: Take(1); break;
                case TagShort: Take(2); break;
                case TagInt or TagFloat: Take(4); break;
                case TagLong or TagDouble: Take(8); break;
                case TagByteArray: Take(Count()); break;
                case TagIntArray: Take(Count() * 4L); break;
                case TagLongArray: Take(Count() * 8L); break;
                case TagString: Text(); break;
                case TagList: SkipList(depth); break;
                case TagCompound: SkipCompound(depth); break;
                default: throw new InvalidDataException($"Unknown tag {type} in the world's file.");
            }
        }

        private void SkipList(int depth)
        {
            var element = Byte();
            var count = Count();
            // An empty list may say its elements are of no type at all, which takes no bytes to skip.
            if (element == TagEnd) return;
            for (var i = 0; i < count; i++) Skip(element, depth + 1);
        }

        private void SkipCompound(int depth)
        {
            while (Byte() is var inner && inner != TagEnd)
            {
                Text();
                Skip(inner, depth + 1);
            }
        }
    }
}

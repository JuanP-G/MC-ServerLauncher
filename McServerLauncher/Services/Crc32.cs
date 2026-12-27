namespace McServerLauncher.Services;

/// <summary>The checksum a zip keeps of each file, computed a piece at a time.</summary>
/// <remarks>.NET has it in a separate package and does not check it when it unpacks.</remarks>
internal static class Crc32
{
    public const uint Start = 0xFFFFFFFF;

    private static readonly uint[] Table = MakeTable();

    /// <summary>The running value after <paramref name="data"/>.</summary>
    public static uint Add(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data) crc = Table[(byte)(crc ^ b)] ^ (crc >> 8);
        return crc;
    }

    /// <summary>The checksum itself, once everything has been added.</summary>
    public static uint End(uint crc) => ~crc;

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var bit = 0; bit < 8; bit++) c = (c & 1) == 0 ? c >> 1 : 0xEDB88320 ^ (c >> 1);
            table[i] = c;
        }
        return table;
    }
}

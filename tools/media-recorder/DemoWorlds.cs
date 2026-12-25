using System.IO.Compression;
using System.Text;
using SkiaSharp;

namespace MediaRecorder;

/// <summary>
/// Made-up single-player worlds, for the new-server panel to list. Only what the app reads of one:
/// a <c>level.dat</c>, a player, a picture and a file with the size of the whole.
/// </summary>
internal static class DemoWorlds
{
    private const byte ByteTag = 1, IntTag = 3, LongTag = 4, TextTag = 8, ListTag = 9, CompoundTag = 10, IntsTag = 11;
    private static readonly int[] Owner = { 0x0a1b2c3d, 0x4e5f4a6b, unchecked((int)0x8c7d9e0f), 0x1a2b3c4d };

    /// <summary>Writes the worlds in <paramref name="game"/>, a <c>.minecraft</c>, and returns its saves folder.</summary>
    public static string Write(string game, Func<string, string, string> text)
    {
        var saves = Path.Combine(game, "saves");
        var now = DateTimeOffset.Now;
        World(saves, text("Supervivencia con Lucía", "Survival with Lucy"), "1.21.11", 4671, 0, 2, false, 412, now.AddDays(-1), null,
            "#8EC5F4", "#5F8F4A", "#6FAE4E", "#7A5638");
        World(saves, text("Mundo técnico", "Technical world"), "1.20.1", 3465, 0, 3, false, 1330, now.AddDays(-4), "fabric",
            "#F2B36B", "#8A4F3A", "#D8B26A", "#B98D4B");
        World(saves, text("Castillo de las colinas", "Castle on the hills"), "26.4.1", 5141, 1, 0, true, 188, now.AddDays(-12), null,
            "#3B4A7A", "#8D8D95", "#3F6B45", "#4A3A2C");
        World(saves, text("Isla nevada", "Snowy island"), "1.21.4", 4189, 0, 1, false, 96, now.AddDays(-40), null,
            "#BFE3EA", "#E8E8EE", "#CFD8DC", "#8FA3AD");
        // Where the game keeps the names of the accounts it has seen, so that the owner has one.
        File.WriteAllText(Path.Combine(game, "usercache.json"),
            """[{"name":"Steve","uuid":"0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d","expiresOn":"2099-01-01 00:00:00 +0000"}]""");
        return saves;
    }

    private static void World(string saves, string name, string version, int format, int mode, int difficulty, bool cheats,
        int megabytes, DateTimeOffset played, string? loader, params string[] colours)
    {
        var folder = Directory.CreateDirectory(Path.Combine(saves, name)).FullName;
        using (var file = File.Create(Path.Combine(folder, "level.dat")))
        using (var zip = new GZipStream(file, CompressionLevel.Fastest))
        using (var w = new Nbt(zip))
        {
            w.Open(string.Empty);
            w.Open("Data");
            w.Int("version", 19133);
            w.Int("DataVersion", format);
            w.Text("LevelName", name);
            w.Int("GameType", mode);
            w.Byte("Difficulty", difficulty);
            w.Byte("allowCommands", cheats ? 1 : 0);
            w.Long("LastPlayed", played.ToUnixTimeMilliseconds());
            w.Texts("ServerBrands", loader ?? "vanilla");
            w.Open("Version");
            w.Int("Id", format);
            w.Text("Name", version);
            w.Close();
            w.Open("Player");
            w.Ints("UUID", Owner);
            w.Close();
            // From 26.1 the world only says whose it is, and the rest is in a file of its own.
            w.Ints("singleplayer_uuid", Owner);
            w.Close();
            w.Close();
        }
        var player = Directory.CreateDirectory(Path.Combine(folder, "players", "data")).FullName;
        File.Copy(Path.Combine(folder, "level.dat"), Path.Combine(player, "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d.dat"));

        // Its size without its bytes: a length nobody wrote takes no time and hardly any disk.
        var region = Directory.CreateDirectory(Path.Combine(folder, "region")).FullName;
        using (var big = File.Create(Path.Combine(region, "r.0.0.mca")))
        {
            if (OperatingSystem.IsWindows()) File.SetAttributes(big.SafeFileHandle, FileAttributes.SparseFile);
            big.SetLength(megabytes * 1024L * 1024);
        }
        Picture(Path.Combine(folder, "icon.png"), colours);
    }

    /// <summary>A landscape of large pixels: sky, hills, ground and earth.</summary>
    private static void Picture(string path, string[] colours)
    {
        using var bmp = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColor.Parse(colours[0]));
        for (var x = 0; x < 16; x++)
        {
            var far = 7 + (int)Math.Round(2 * Math.Sin(x / 2.1 + colours[1][2]));
            var near = 11 + (int)Math.Round(1.3 * Math.Sin(x / 1.4 + colours[2][3]));
            Column(x, far, near, colours[1]);
            Column(x, near, near + 1, colours[2]);
            Column(x, near + 1, 16, colours[3]);
        }
        using var data = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());

        void Column(int x, int from, int to, string colour)
        {
            using var paint = new SKPaint { Color = SKColor.Parse(colour) };
            canvas.DrawRect(x * 4, from * 4, 4, (to - from) * 4, paint);
        }
    }

    /// <summary>Writes the few kinds of NBT values a <c>level.dat</c> needs here.</summary>
    private sealed class Nbt : BinaryWriter
    {
        public Nbt(Stream stream) : base(stream) { }

        public void Open(string name) => Head(CompoundTag, name);
        public void Close() => Write((byte)0);
        public void Byte(string name, int value) { Head(ByteTag, name); Write((byte)value); }
        public void Int(string name, int value) { Head(IntTag, name); Big(value); }
        public void Text(string name, string value) { Head(TextTag, name); Body(value); }
        public void Texts(string name, string only) { Head(ListTag, name); Write(TextTag); Big(1); Body(only); }

        public void Long(string name, long value)
        {
            Head(LongTag, name);
            Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value));
        }

        public void Ints(string name, int[] values)
        {
            Head(IntsTag, name);
            Big(values.Length);
            foreach (var value in values) Big(value);
        }

        private void Head(byte kind, string name) { Write(kind); Body(name); }
        private void Big(int value) => Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value));

        private void Body(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((ushort)bytes.Length));
            Write(bytes);
        }
    }
}

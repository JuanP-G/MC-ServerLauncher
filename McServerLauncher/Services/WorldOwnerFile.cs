using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace McServerLauncher.Services;

/// <summary>
/// Moves the player a single-player world belongs to into a file of their own, where a server looks.
/// </summary>
/// <remarks>
/// <para>
/// Up to 1.21.11 the game keeps its owner inside <c>level.dat</c> and loads them from there, whatever
/// account plays. A server only opens <c>playerdata/&lt;id&gt;.dat</c>. Often that file is there too,
/// written at the same time, but it can be missing or older, and then the owner would come in with
/// nothing, or with what they had weeks ago. Seen on a real world without it: opened by 26.4.1, the
/// inventory was gone and nothing said so.
/// </para>
/// <para>
/// The bytes are moved as they are, not read and written again: this app does not know every field a
/// mod or a newer version adds, and must not lose them.
/// </para>
/// <para>
/// It leaves <c>level.dat</c> without its copy, as a server's own worlds are. Kept there, it would age
/// while the server is played, and a backup made into a server again, or taken back to single-player,
/// would give the owner their old things.
/// </para>
/// <para>
/// Called on a copy when it is made, and before every start on a world the server shares with the game
/// (<see cref="SharedWorld"/>). There the game finds the player again in the same file: with none in
/// <c>level.dat</c>, 1.21.11 loads it from <c>playerdata</c>.
/// </para>
/// </remarks>
internal static class WorldOwnerFile
{
    /// <summary>Gives the owner of the world in <paramref name="worldFolder"/> a player file.</summary>
    /// <param name="worldFolder">The world.</param>
    /// <param name="world">What it was read as.</param>
    /// <param name="newest">
    /// Whether what is in <c>level.dat</c> is known to be the latest, whoever had the world before.
    /// </param>
    public static void Write(string worldFolder, SinglePlayerWorld world, bool newest = false)
    {
        if (world.OwnerData != OwnerData.InWorldFile || world.Owner is not { } owner) return;

        var levelPath = Path.Combine(worldFolder, "level.dat");
        NbtDocument? level;
        using (var stream = File.OpenRead(levelPath)) level = NbtDocument.Read(stream);
        if (level?.Find("Data", "Player") is not { Type: NbtDocument.Compound } player)
            throw new InvalidDataException("The world's owner is no longer in level.dat");

        var target = Path.Combine(worldFolder, SinglePlayerWorldReader.PlayerFile(owner, newLayout: false));
        // A server that had the world kept this file up to date, and never the copy in level.dat.
        if (newest || !world.PlayedOnAServer || !File.Exists(target))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            WriteAtomically(target, PlayerDocument(player.Payload, level.Find("Data", "Player", "DataVersion") is null
                ? world.DataVersion
                : null));
        }

        WriteAtomically(levelPath, level.Without("Data", "Player"));
    }

    /// <summary>The player as a file of its own: a nameless root around the same bytes.</summary>
    /// <param name="player">The compound, up to and including its end mark.</param>
    /// <param name="dataVersion">
    /// The format it is in, when the player does not say. Without it the game takes the file for one
    /// from the oldest versions and converts what needs no conversion.
    /// </param>
    private static byte[] PlayerDocument(ReadOnlyMemory<byte> player, int? dataVersion)
    {
        using var file = new MemoryStream();
        file.Write([NbtDocument.Compound, 0, 0]);
        if (dataVersion is { } version)
        {
            file.Write([NbtDocument.Int, 0, (byte)"DataVersion".Length]);
            file.Write(Encoding.ASCII.GetBytes("DataVersion"));
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, version);
            file.Write(number);
        }
        file.Write(player.Span);
        return file.ToArray();
    }

    private static void WriteAtomically(string path, byte[] nbt)
    {
        var tmp = path + ".tmp";
        using (var stream = File.Create(tmp))
        using (var gz = new GZipStream(stream, CompressionLevel.Optimal))
            gz.Write(nbt);
        File.Move(tmp, path, overwrite: true);
    }
}

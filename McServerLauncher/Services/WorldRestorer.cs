using System.IO.Compression;

namespace McServerLauncher.Services;

/// <summary>
/// Puts a backup's world, and the dimensions it carries, in place of the ones on disk: all of it or
/// none of it.
/// </summary>
internal static class WorldRestorer
{
    /// <summary>
    /// Puts the contents of <paramref name="zipPath"/> where <paramref name="worldDir"/> is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The zip is unpacked beside the world first, and only a complete copy takes its place, by
    /// renaming. This used to delete the world and then unpack into the empty folder, so a damaged
    /// zip or a full disk left half a world behind; the safety backup was there, but nothing said it
    /// was needed. Now a failed unpack leaves the world exactly as it was.
    /// </para>
    /// <para>
    /// Both temporary folders are siblings of the world, so the renames stay on one volume, and
    /// leftovers of a restore interrupted by a crash are cleared before starting.
    /// </para>
    /// <para>
    /// The Nether and the End a Paper server keeps beside the world (see <see cref="WorldLayout.DimensionSuffixes"/>)
    /// are swapped with it as one unit: if any part cannot be put in place, every part already swapped
    /// goes back, so the world never ends up from one moment and its dimensions from another. A zip
    /// without them — made before they were backed up — leaves the ones on disk as they are.
    /// </para>
    /// </remarks>
    internal static void ReplaceWorld(string worldDir, string zipPath)
    {
        if (!ZipHoldsDimensions(zipPath))
        {
            ReplaceFolder(worldDir, zipPath);
            return;
        }

        var units = WorldLayout.DimensionSuffixes.Select(suffix => worldDir + suffix).Prepend(worldDir).ToList();
        foreach (var unit in units)
        {
            DeleteFolder(unit + ".restoring");
            DeleteFolder(unit + ".replaced");
        }

        var swapped = new List<string>();
        try
        {
            var present = UnpackWithDimensions(worldDir, zipPath);
            SwapIn(present, swapped);
        }
        catch
        {
            RollBack(units, swapped);
            throw;
        }
        finally
        {
            foreach (var unit in units)
            {
                try { DeleteFolder(unit + ".restoring"); } catch { /* cleared by the next restore */ }
            }
        }

        // Best-effort: a file held open by an antivirus can keep one around until next time.
        foreach (var unit in swapped)
        {
            try { DeleteFolder(unit + ".replaced"); } catch { /* cleared by the next restore */ }
        }
    }

    /// <summary>
    /// Unpacks the zip into <c>&lt;world&gt;.restoring</c> and moves its dimensions out beside it, each
    /// into its own <c>.restoring</c> folder, as Paper expects them. Returns the units to swap in: the
    /// world, and each dimension the zip carried.
    /// </summary>
    private static List<string> UnpackWithDimensions(string worldDir, string zipPath)
    {
        var incoming = worldDir + ".restoring";
        Directory.CreateDirectory(incoming);
        ZipFile.ExtractToDirectory(zipPath, incoming, overwriteFiles: true);

        // The dimensions come out of the world's folder to sit beside it, as Paper expects them.
        var dimensions = Path.Combine(incoming, WorldLayout.DimensionsRoot);
        var present = new List<string> { worldDir };
        foreach (var suffix in WorldLayout.DimensionSuffixes)
        {
            var packed = Path.Combine(dimensions, suffix);
            if (!Directory.Exists(packed)) continue;
            Directory.Move(packed, worldDir + suffix + ".restoring");
            present.Add(worldDir + suffix);
        }
        DeleteFolder(dimensions);
        return present;
    }

    /// <summary>
    /// Puts each unpacked unit in place of the one on disk, which is kept as <c>.replaced</c>.
    /// <paramref name="swapped"/> grows as it goes, so a failure halfway knows what to undo.
    /// </summary>
    private static void SwapIn(List<string> present, List<string> swapped)
    {
        foreach (var unit in present)
        {
            if (Directory.Exists(unit)) Directory.Move(unit, unit + ".replaced");
            Directory.Move(unit + ".restoring", unit);
            swapped.Add(unit);
        }
    }

    /// <summary>Every part back as it was, newest first; a part that never moved is still in place.</summary>
    private static void RollBack(List<string> units, List<string> swapped)
    {
        foreach (var unit in units.Where(u => !swapped.Contains(u)))
        {
            try
            {
                if (!Directory.Exists(unit) && Directory.Exists(unit + ".replaced"))
                    Directory.Move(unit + ".replaced", unit);
            }
            catch { /* best-effort: the before-restore backup still has it */ }
        }
        for (var i = swapped.Count - 1; i >= 0; i--)
        {
            try
            {
                DeleteFolder(swapped[i]);
                if (Directory.Exists(swapped[i] + ".replaced"))
                    Directory.Move(swapped[i] + ".replaced", swapped[i]);
            }
            catch { /* best-effort: the before-restore backup still has it */ }
        }
    }

    /// <summary>Whether a zip carries sibling dimensions, as only the newer ones do.</summary>
    private static bool ZipHoldsDimensions(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var root = WorldLayout.DimensionsRoot + "/";
            return zip.Entries.Any(e => e.FullName.StartsWith(root, StringComparison.Ordinal));
        }
        catch
        {
            return false;   // not a zip at all: ReplaceFolder fails on it, leaving the world as it was
        }
    }

    /// <summary>Puts <paramref name="zipPath"/> where <paramref name="worldDir"/> is, on its own.</summary>
    private static void ReplaceFolder(string worldDir, string zipPath)
    {
        var incoming = worldDir + ".restoring";
        var outgoing = worldDir + ".replaced";
        DeleteFolder(incoming);
        DeleteFolder(outgoing);

        try
        {
            Directory.CreateDirectory(incoming);
            ZipFile.ExtractToDirectory(zipPath, incoming, overwriteFiles: true);
        }
        catch
        {
            DeleteFolder(incoming);
            throw;   // the world was never touched
        }

        try
        {
            if (Directory.Exists(worldDir)) Directory.Move(worldDir, outgoing);
            try
            {
                Directory.Move(incoming, worldDir);
            }
            catch
            {
                // Put the old world back rather than leave none at all.
                if (!Directory.Exists(worldDir) && Directory.Exists(outgoing)) Directory.Move(outgoing,
                    worldDir);
                throw;
            }
        }
        finally
        {
            // A whole second copy of the world, if moving the old one aside failed (a file in use).
            try { DeleteFolder(incoming); } catch { /* cleared by the next restore */ }
        }

        // Best-effort: a file held open by an antivirus can keep this one around until next time.
        try { DeleteFolder(outgoing); } catch { /* cleared by the next restore */ }
    }

    /// <summary>Deletes a folder and what is in it, never what a link inside it points to.</summary>
    /// <remarks>
    /// On Windows the links are removed first, one by one: a recursive delete that meets a junction
    /// reports an error and leaves the folder behind, and which error depends on the machine.
    /// </remarks>
    private static void DeleteFolder(string path)
    {
        if (!Directory.Exists(path)) return;

        if (OperatingSystem.IsWindows())
        {
            var folder = new DirectoryInfo(path);
            if (folder.LinkTarget is not null)
            {
                folder.Delete();
                return;
            }
            Unlink(folder);
        }

        Directory.Delete(path, recursive: true);
    }

    /// <summary>Removes the directory links at any depth below <paramref name="folder"/>.</summary>
    private static void Unlink(DirectoryInfo folder)
    {
        foreach (var dir in folder.EnumerateDirectories())
        {
            if (dir.LinkTarget is null) Unlink(dir);
            else dir.Delete();   // not recursive: the link goes, what it points to stays
        }
    }
}

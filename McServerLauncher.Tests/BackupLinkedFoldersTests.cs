using System.Diagnostics;
using System.IO.Compression;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Folders linked into a world: copied, named, restorable, and never gone round in circles.</summary>
public class BackupLinkedFoldersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mcsl-links-").FullName;
    private readonly List<string> _links = new();

    private string World => Path.Combine(_root, "world");
    private string Outside => Path.Combine(_root, "outside");
    private ServerConfig Config => new() { Name = "enlaces", FolderPath = _root };

    public BackupLinkedFoldersTests()
    {
        Directory.CreateDirectory(World);
        File.WriteAllText(Path.Combine(World, "level.dat"), "x");
        Directory.CreateDirectory(Outside);
        File.WriteAllText(Path.Combine(Outside, "r.0.0.mca"), "y");
    }

    public void Dispose()
    {
        // The links first, one by one: a recursive delete trips over a junction on Windows.
        foreach (var link in _links)
            try { Directory.Delete(link); } catch { /* already gone */ }
        try { Directory.Delete(_root, recursive: true); } catch { /* temporary folder */ }
    }

    private void Link(string link, string target)
    {
        // A junction needs no privilege on Windows; a symbolic link there does.
        if (OperatingSystem.IsWindows())
            Process.Start("cmd", new[] { "/c", "mklink", "/J", link, target })!.WaitForExit();
        else
            Directory.CreateSymbolicLink(link, target);
        _links.Add(link);
    }

    private sealed class Lines : IProgress<string>
    {
        public List<string> All { get; } = new();
        public void Report(string value) => All.Add(value);
    }

    private static string[] Names(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToArray();
    }

    [Fact]
    public async Task ALinkedFolderIsCopiedAndSaid()
    {
        Link(Path.Combine(World, "DIM-1"), Outside);
        var log = new Lines();

        var zip = await new WorldBackupService().CreateBackupAsync(Config, "manual", log);

        Assert.Equal(new[] { "DIM-1/r.0.0.mca", "level.dat" }, Names(zip!));
        Assert.Contains(Localizer.Format("Msg_BackupLinkedFoldersFmt", "DIM-1"), log.All);
    }

    [Fact]
    public async Task ALinkBackToTheWorldDoesNotFailTheBackup()
    {
        Link(Path.Combine(World, "loop"), World);
        // And the long way round: out of the world, and a link there that comes back.
        Link(Path.Combine(World, "away"), Outside);
        Link(Path.Combine(Outside, "back"), World);

        // With a limit: when this went wrong it did not fail, it never finished.
        var zip = await Task.Run(() => new WorldBackupService().CreateBackupAsync(Config, "manual"))
            .WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(new[] { "away/r.0.0.mca", "level.dat" }, Names(zip!));
    }

    [Fact]
    public async Task ALinkInADimensionBesideTheWorldIsNamedByItsFolder()
    {
        var nether = Directory.CreateDirectory(World + "_nether").FullName;
        Link(Path.Combine(nether, "DIM-1"), Outside);
        var log = new Lines();

        await new WorldBackupService().CreateBackupAsync(Config, "manual", log);

        Assert.Contains(Localizer.Format("Msg_BackupLinkedFoldersFmt", "world_nether/DIM-1"), log.All);
    }

    [Fact]
    public async Task RestoringLeavesOrdinaryFoldersAndNoLeftovers()
    {
        var linked = Path.Combine(World, "DIM-1");
        Link(linked, Outside);
        var service = new WorldBackupService();
        var zip = await service.CreateBackupAsync(Config, "manual");

        await service.RestoreBackupAsync(Config, zip!);

        Assert.Null(new DirectoryInfo(linked).LinkTarget);
        Assert.True(File.Exists(Path.Combine(linked, "r.0.0.mca")));
        Assert.True(File.Exists(Path.Combine(Outside, "r.0.0.mca")));   // what it pointed to is untouched
        Assert.False(Directory.Exists(World + ".replaced"));
    }
}

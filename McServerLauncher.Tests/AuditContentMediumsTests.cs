using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Three of the 2026-11-09 audit's findings about content: a modpack export that fails must not
/// destroy the pack that was there, a failed loader change gives the mods back, and a Paper server
/// is pointed at Floodgate's plugin key rather than the modded one.
/// </summary>
public class AuditContentMediumsTests : IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(), "mcl-audit-content-" + Guid.NewGuid().ToString("N"));

    public AuditContentMediumsTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temp folder */ }
    }

    [Fact]
    public void AFailedExportKeepsThePreviousPackAndLeavesNoTempFile()
    {
        var pack = Path.Combine(_folder, "pack.zip");
        File.WriteAllText(pack, "the previous pack");

        Assert.ThrowsAny<IOException>(() => ModpackWriter.Write(
            pack, "mods", new[] { Path.Combine(_folder, "missing.jar") }, Array.Empty<ModpackWriter.TextFile>()));

        Assert.Equal("the previous pack", File.ReadAllText(pack));
        Assert.False(File.Exists(pack + ".part"));
    }

    [Fact]
    public void ArchivedModsComeBackWhenTheInstallFails()
    {
        var mods = Path.Combine(_folder, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "waystones.jar"), "");

        var archived = ContentMigrationService.ArchiveIfFamilyChanged(
            _folder, ServerType.NeoForge, ServerType.Paper, new DateTime(2026, 8, 30, 14, 5, 9));
        Assert.NotNull(archived);
        Assert.False(Directory.Exists(mods));

        // The installer may have created the folder again, empty.
        Directory.CreateDirectory(Path.Combine(mods, ".index"));

        Assert.True(ContentMigrationService.RestoreArchived(_folder, ServerType.NeoForge, archived!));
        Assert.True(File.Exists(Path.Combine(mods, "waystones.jar")));
        Assert.False(Directory.Exists(Path.Combine(_folder, archived!)));
    }

    [Fact]
    public void ArchivedModsStayAsideWhenTheOriginalFolderHasContentAgain()
    {
        var mods = Path.Combine(_folder, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "old.jar"), "");
        var archived = ContentMigrationService.ArchiveIfFamilyChanged(
            _folder, ServerType.NeoForge, ServerType.Paper, DateTime.Now)!;

        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "new.jar"), "");

        Assert.False(ContentMigrationService.RestoreArchived(_folder, ServerType.NeoForge, archived));
        Assert.True(File.Exists(Path.Combine(mods, "new.jar")));
        Assert.True(File.Exists(Path.Combine(_folder, archived, "old.jar")));
    }

    [Theory]
    [InlineData(ServerType.Paper, "../floodgate/key.pem")]
    [InlineData(ServerType.Purpur, "../floodgate/key.pem")]
    [InlineData(ServerType.Fabric, "../floodgate/key.pem")]
    public void FloodgateKeyPathFollowsWhereEachBuildKeepsItsKey(ServerType type, string expected)
    {
        var config = new ServerConfig { FolderPath = _folder, Type = type };

        Assert.Equal(expected, CrossplayService.FloodgateKeyPath(config));
    }
}

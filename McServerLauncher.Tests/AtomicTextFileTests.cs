using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Two parts of the app writing the same config at once.</summary>
public class AtomicTextFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-atomic-").FullName;

    /// <summary>
    /// The firewall check reads Geyser's config in the background while the settings page saves it.
    /// </summary>
    /// <remarks>Its open file made that save, or the deletion of the folder, fail as "in use".</remarks>
    [Fact]
    public void ReadingAFileDoesNotStopItBeingSavedOrDeleted()
    {
        var path = Path.Combine(_folder, "shared", "config.yml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicTextFile.WriteIfChanged(path, "port: 1");

        using (AtomicTextFile.OpenShared(path))
            Assert.True(AtomicTextFile.WriteIfChanged(path, "port: 2"));
        Assert.Equal("port: 2", AtomicTextFile.Read(path));

        using (AtomicTextFile.OpenShared(path))
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
    }

    [Fact]
    public void AWriteDoesNotShareItsTemporaryFile()
    {
        var path = Path.Combine(_folder, "config.yml");
        // Another writer's half-written copy under the old shared name, still open.
        using var other = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None);

        Assert.True(AtomicTextFile.WriteIfChanged(path, "port: 1"));
        Assert.Equal("port: 1", File.ReadAllText(path));
    }

    [Fact]
    public void ManyWritersAtOnceLeaveOneWholeText()
    {
        var path = Path.Combine(_folder, "config.yml");
        var texts = Enumerable.Range(0, 8).Select(i => new string((char)('a' + i), 20_000)).ToArray();

        Parallel.For(0, 200, i => AtomicTextFile.WriteIfChanged(path, texts[i % texts.Length]));

        Assert.Contains(File.ReadAllText(path), texts);
        Assert.Equal(new[] { path }, Directory.GetFiles(_folder));
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* best-effort */ }
    }
}

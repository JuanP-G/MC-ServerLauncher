using System.IO.Compression;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Jars whose metadata expands far beyond anything a real mod ships.</summary>
public class JarBombTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mcsl-bomb-").FullName;

    private static byte[] FabricJar(string id, int padding = 0, params byte[][] nested)
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var meta = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open()))
                meta.Write($"{{\"id\":\"{id}\",\"pad\":\"{new string('a', padding)}\"}}");
            for (var i = 0; i < nested.Length; i++)
            {
                using var inner = zip.CreateEntry($"META-INF/jars/{i}.jar").Open();
                inner.Write(nested[i]);
            }
        }

        return bytes.ToArray();
    }

    private string Save(byte[] jar)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".jar");
        File.WriteAllBytes(path, jar);
        return path;
    }

    [Fact]
    public void MetadataThatExpandsBeyondAnyRealModIsNotRead()
    {
        var jar = Save(FabricJar("bomb", padding: 5 * 1024 * 1024));

        Assert.Empty(ContentManifest.Read(jar, ServerType.Fabric).Provides);
    }

    [Fact]
    public void JarsInsideAJarShareOneBudget()
    {
        // Each is within the per-jar limit; together they are not.
        var inside = new[] { "one", "two", "three" }.Select(id => FabricJar(id, padding: 2000)).ToArray();
        var jar = Save(FabricJar("outer", 0, inside));

        var room = inside[0].Length + inside[1].Length;
        var provides = ContentManifest.Read(jar, ServerType.Fabric, nestedTotalBytes: room).Provides;

        Assert.Equal(new[] { "outer", "one", "two" }, provides);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best-effort */ }
    }
}

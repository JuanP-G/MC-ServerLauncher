using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using McServerLauncher.Models;
using McServerLauncher.Services;
using Xunit;

namespace McServerLauncher.Tests;

/// <summary>
/// Jars that carry both a plugin manifest and a Fabric one, as ViaVersion and ViaBackwards do. Each
/// server type has to read the one its own loader reads.
/// </summary>
public class UniversalJarTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcl-universal-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* harmless */ }
    }

    private string Jar(string fileName, params (string Name, string Content)[] entries)
    {
        var path = Path.Combine(_folder, fileName);
        using var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }

        return path;
    }

    private string ViaVersion() => Jar("ViaVersion.jar",
        ("plugin.yml", "name: ViaVersion\nversion: 5.12.4\n"),
        ("fabric.mod.json", """{"schemaVersion": 1, "id": "viaversion", "depends": {"viafabric": "*"}}"""));

    private string ViaBackwards() => Jar("ViaBackwards.jar",
        ("plugin.yml", "name: ViaBackwards\ndepend: [ViaVersion]\n"),
        ("fabric.mod.json",
            """{"schemaVersion": 1, "id": "viabackwards", "depends": {"viaversion": "*", "viafabric": "*"}}"""));

    [Theory]
    [InlineData(ServerType.Paper)]
    [InlineData(ServerType.Purpur)]
    public void APluginServerIsNotAskedForTheFabricSideOfAUniversalJar(ServerType type)
    {
        var jars = new[] { ViaVersion(), ViaBackwards() };

        Assert.Empty(ContentDependencyCheck.Check(ContentManifest.ReadFolder(_folder, type)));
        Assert.All(jars, jar => Assert.Empty(ModDependencyService.DeclaredModIds(jar, type)));
    }

    [Fact]
    public void APluginServerStillSeesAMissingPlugin()
    {
        ViaBackwards();

        var missing = ContentDependencyCheck.Check(ContentManifest.ReadFolder(_folder, ServerType.Paper));

        Assert.Equal("ViaVersion", Assert.Single(missing).Id);
    }

    [Theory]
    [InlineData(ServerType.Paper, null)]
    [InlineData(ServerType.Fabric, "viafabric")]
    public void TheCheckBeforeAStartReadsTheServersOwnFormat(ServerType type, string? expected)
    {
        var config = new ServerConfig { Type = type, FolderPath = _folder };
        var content = Directory.CreateDirectory(ContentManifest.FolderOf(config)).FullName;
        foreach (var jar in new[] { ViaVersion(), ViaBackwards() })
            File.Move(jar, Path.Combine(content, Path.GetFileName(jar)));

        var missing = ContentDependencyCheck.CheckServer(config);

        Assert.Equal(expected, missing.SingleOrDefault()?.Id);
    }

    [Fact]
    public void AFabricServerStillReadsTheFabricSide()
    {
        ViaVersion();
        var backwards = ViaBackwards();

        var missing = ContentDependencyCheck.Check(ContentManifest.ReadFolder(_folder, ServerType.Fabric));

        Assert.Equal("viafabric", Assert.Single(missing).Id);
        Assert.Contains("viafabric", ModDependencyService.DeclaredModIds(backwards, ServerType.Fabric));
    }

    [Theory]
    [InlineData(ServerType.Forge)]
    [InlineData(ServerType.NeoForge)]
    public void AForgeServerPrefersModsToml(ServerType type)
    {
        var jar = Jar("both.jar",
            ("fabric.mod.json", """{"id": "both", "depends": {"fabric-api": "*"}}"""),
            ("META-INF/mods.toml", "[[mods]]\nmodId=\"both\"\n"));

        Assert.Empty(ContentManifest.Read(jar, type).Requires);
        Assert.Empty(ModDependencyService.DeclaredModIds(jar, type));
    }

    [Theory]
    [InlineData(ServerType.Paper)]
    [InlineData(ServerType.NeoForge)]
    public void AJarWithOneFormatReadsTheSameEverywhere(ServerType type)
    {
        var jar = Jar("only.jar", ("fabric.mod.json", """{"id": "only", "depends": {"fabric-api": "*"}}"""));

        Assert.Equal(new[] { "fabric-api" }, ContentManifest.Read(jar, type).Requires);
    }

    [Fact]
    public void TheCacheDoesNotServeOneTypesReadingToAnother()
    {
        var jar = ViaBackwards();
        var cache = new ContentManifestCache();

        Assert.Equal("ViaBackwards", cache.Read(jar, ServerType.Paper).Id);
        Assert.Equal("viabackwards", cache.Read(jar, ServerType.Fabric).Id);
    }
}

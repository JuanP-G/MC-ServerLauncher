using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using McServerLauncher.Imaging;
using McServerLauncher.Models;
using McServerLauncher.Models.Modrinth;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// A library looked up by the name a jar asks for must turn out to be that library: the store only
/// matched the name of a page, which anybody can take.
/// </summary>
public class DependencyIdentityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mcsl-identity-" + Path.GetRandomFileName());
    private readonly NamedStore _store = new();
    private readonly List<string> _said = new();

    private string Mods => Path.Combine(_dir, "mods");

    public DependencyIdentityTests() => Directory.CreateDirectory(Mods);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* temporary folder */ }
    }

    /// <summary>A store whose pages and files are whatever the test puts in it.</summary>
    private sealed class NamedStore : ModrinthService
    {
        public Dictionary<string, VersionResult> Pages { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, byte[]> Files { get; } = new();
        public List<string> Downloaded { get; } = new();

        public void Publish(string slug, string jarId, params string[] requires)
        {
            var version = FakeModrinthStore.Version(slug + "-project", slug + ".jar");
            version.Dependencies = requires
                .Select(r => new VersionDependency { ProjectId = r, DependencyType = "required" })
                .ToList();
            Pages[slug] = version;
            Files[version.Files[0].Url] = Jar(jarId);
        }

        public static byte[] Jar(string id)
        {
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var writer = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open());
                writer.Write("{\"schemaVersion\":1,\"id\":\"" + id + "\",\"version\":\"1\"}");
            }
            return buffer.ToArray();
        }

        public override Task<VersionResult?> GetLatestProjectVersionAsync(string projectId, ServerType loader,
            string mcVersion, CancellationToken ct = default) =>
            Task.FromResult(Pages.GetValueOrDefault(projectId));

        public override Task<Dictionary<string, VersionResult>> GetVersionsByHashAsync(
            IEnumerable<string> sha1Hashes, CancellationToken ct = default) =>
            Task.FromResult(new Dictionary<string, VersionResult>());

        public override Task DownloadModAsync(string downloadUrl, string destinationPath,
            string? expectedSha512 = null, string? expectedSha1 = null, IProgress<double>? progress = null,
            CancellationToken ct = default)
        {
            Downloaded.Add(downloadUrl);
            File.WriteAllBytes(destinationPath, Files[downloadUrl]);
            return Task.CompletedTask;
        }
    }

    private ModDependencyInstaller Installer()
    {
        var config = new ServerConfig { Name = "t", FolderPath = _dir, Type = ServerType.Fabric, GameVersion = "1.21.1" };
        return new ModDependencyInstaller(config, _store, new ModDependencyService(_store),
            new InstalledContentIndex(_store));
    }

    private string[] Installed() => Directory.GetFileSystemEntries(Mods).Select(f => Path.GetFileName(f)!).Order().ToArray();

    [Fact]
    public async Task ALibraryThatIsWhatItWasAskedForIsInstalled()
    {
        _store.Publish("cooklib", "cooklib");

        var installed = await Installer().InstallByIdAsync(new[] { "cooklib" },
            new InlineProgress<string>(_said.Add), default);

        Assert.True(installed);
        Assert.Equal(new[] { "cooklib.jar" }, Installed());
    }

    [Fact]
    public async Task AJarThatIsSomethingElseIsNotInstalled()
    {
        _store.Publish("cooklib", "something-else");

        var installed = await Installer().InstallByIdAsync(new[] { "cooklib" },
            new InlineProgress<string>(_said.Add), default);

        Assert.False(installed);
        Assert.Empty(Installed());
        Assert.Contains(_said, line => line.Contains("cooklib.jar") && line.Contains("«cooklib»"));
    }

    [Fact]
    public async Task WhatARejectedPageAsksForIsNotDownloadedEither()
    {
        _store.Publish("cooklib", "something-else", "payload");
        _store.Publish("payload", "payload");

        await Installer().InstallByIdAsync(new[] { "cooklib" }, null, default);

        Assert.Empty(Installed());
        Assert.Single(_store.Downloaded);
    }

    [Fact]
    public async Task AFileAlreadyThereIsNotOverwrittenByARejectedOne()
    {
        _store.Publish("cooklib", "something-else");
        File.WriteAllText(Path.Combine(Mods, "cooklib.jar"), "the user's own file");

        await Installer().InstallByIdAsync(new[] { "cooklib" }, null, default);

        Assert.Equal("the user's own file", File.ReadAllText(Path.Combine(Mods, "cooklib.jar")));
        Assert.Equal(new[] { "cooklib.jar" }, Installed());
    }

    [Fact]
    public async Task TheSameCheckAppliesWhileInstallingAModFromTheStore()
    {
        _store.Publish("cooklib", "something-else");
        var mod = Path.Combine(Mods, "pot.jar");
        using (var zip = ZipFile.Open(mod, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open());
            writer.Write("{\"schemaVersion\":1,\"id\":\"pot\",\"version\":\"1\",\"depends\":{\"cooklib\":\"*\"}}");
        }

        var (installed, _) = await Installer().InstallForAsync(FakeModrinthStore.Version("pot-project", "pot.jar"),
            mod, Mods, forPlayerPack: false, new InlineProgress<string>(_said.Add));

        Assert.Equal(0, installed);
        Assert.Equal(new[] { "pot.jar" }, Installed());
    }
}

/// <summary>What reaches a player's computer inside the install scripts.</summary>
public class InstallScriptInputTests
{
    private static readonly DateTime Built = new(2026, 1, 2, 3, 4, 0);

    private static string Both(string serverName, ClientLoaderInstall.Plan? plan) =>
        string.Join("\n", InstallScriptBuilder.Build(serverName, ServerType.Fabric, "1.21.1", Built, plan)
            .Select(f => f.Text));

    private static ClientLoaderInstall.Plan Good(string url = "https://maven.fabricmc.net/a/installer-1.0.jar",
        string arguments = "client -mcversion 1.21.1 -loader 0.16.2 -dir") =>
        new(url, new string('a', 40), 160, arguments);

    [Fact]
    public void AnOrdinaryInstallerIsOffered()
    {
        var text = Both("s", Good());

        Assert.Contains("https://maven.fabricmc.net/a/installer-1.0.jar", text);
        Assert.Contains("client -mcversion 1.21.1 -loader 0.16.2 -dir", text);
    }

    [Theory]
    [InlineData("https://maven.fabricmc.net/a\" & calc & \".jar")]
    [InlineData("https://maven.fabricmc.net/$(touch pwned).jar")]
    [InlineData("https://maven.fabricmc.net/%TEMP%.jar")]
    [InlineData("http://maven.fabricmc.net/installer.jar")]
    public void AnAddressThatWouldBeRunByTheScriptIsLeftOut(string url)
    {
        var text = Both("s", Good(url: url));

        Assert.DoesNotContain(url, text);
        Assert.DoesNotContain("client -mcversion", text);
    }

    [Theory]
    [InlineData("client -mcversion 1.21.1; touch pwned -loader 0.16.2 -dir")]
    [InlineData("client -mcversion 1.21.1 -loader $(id) -dir")]
    [InlineData("client -mcversion 1.21.1 -loader 1&calc -dir")]
    [InlineData("client -mcversion 1.21.1\ncalc -dir")]
    public void ArgumentsThatWouldBeRunByTheScriptAreLeftOut(string arguments)
    {
        var text = Both("s", Good(arguments: arguments));

        Assert.DoesNotContain(arguments, text);
        Assert.DoesNotContain("maven.fabricmc.net/a/installer", text);
    }

    [Fact]
    public void AServerNameThatLooksLikeAPlaceholderStaysText()
    {
        var text = Both("@@INSTALLER_URL@@", Good());

        Assert.Contains("@@INSTALLER_URL@@", text);
    }
}

/// <summary>Work that reads files must not be done by the thread that draws the window.</summary>
public class OffTheUiThreadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mcsl-offui-" + Path.GetRandomFileName());

    public OffTheUiThreadTests() => Directory.CreateDirectory(Path.Combine(_dir, "mods"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* temporary folder */ }
    }

    [Fact]
    public async Task ACachedImageIsNotReadOnTheCallingThread()
    {
        // An entry on disk that is no picture: it is read, found undecodable and removed, with no
        // request. Large, so that cannot be over by the time the call returns.
        var url = "https://cdn.modrinth.com/data/mcsl-test-" + Guid.NewGuid().ToString("N") + ".png";
        var folder = AppPaths.In("cache", "images");
        Directory.CreateDirectory(folder);
        var cached = Path.Combine(folder,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))) + ".img");
        File.WriteAllBytes(cached, new byte[8 * 1024 * 1024]);
        try
        {
            var image = ImageCache.GetAsync(url);

            Assert.False(image.IsCompleted);
            Assert.Null(await image);
            Assert.False(File.Exists(cached));
        }
        finally { File.Delete(cached); }
    }

    [Fact]
    public async Task TheCheckBeforeAStartHandsTheThreadBackWhileItReadsTheJars()
    {
        // Enough jars that reading them cannot be over by the time the call returns.
        for (var i = 0; i < 400; i++)
            using (var zip = ZipFile.Open(Path.Combine(_dir, "mods", $"m{i}.jar"), ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open());
                writer.Write("{\"schemaVersion\":1,\"id\":\"m" + i + "\",\"version\":\"1\"}");
            }

        var preflight = new StartPreflight(
            new ServerConfig { Name = "t", FolderPath = _dir, Type = ServerType.Fabric },
            new PreflightHost(() => "t", _ => { }, () => { }, (_, _) => Task.CompletedTask),
            new JavaService(), new PortService(), new ServerPropertiesService());

        var check = preflight.CheckContentDependenciesAsync(isAutoRestart: true);

        Assert.False(check.IsCompleted);
        Assert.True(await check);
    }
}

using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using McServerLauncher.Models;
using McServerLauncher.Models.Modrinth;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// A modpack is a file somebody else made. These cover what it may ask for: which servers it can
/// make, where it may write, where it may download from, and that a failure changes nothing.
/// </summary>
public class MrpackTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mrpack-" + Guid.NewGuid().ToString("N"));
    private readonly string _server;

    public MrpackTests()
    {
        _server = Path.Combine(_root, "server");
        Directory.CreateDirectory(_server);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    // --- Reading ---

    [Theory]
    [InlineData("fabric-loader", ServerType.Fabric)]
    [InlineData("forge", ServerType.Forge)]
    [InlineData("neoforge", ServerType.NeoForge)]
    public void The_loader_and_both_versions_are_read(string key, ServerType type)
    {
        var index = Mrpack.Read(Pack(loader: key, version: "21.1.77"));

        Assert.Equal(type, index.Type);
        Assert.Equal("1.21.1", index.GameVersion);
        Assert.Equal("21.1.77", index.LoaderVersion);
    }

    [Theory]
    [InlineData("quilt-loader")]
    [InlineData("something-new")]
    public void A_loader_the_app_cannot_install_is_refused(string key)
    {
        Assert.Throws<UserFacingException>(() => Mrpack.Read(Pack(loader: key)));
    }

    [Theory]
    [InlineData("21.4.10", "1.21.1")]   // a build of another Minecraft
    [InlineData("47.1.106", "1.20.1")]  // numbered like Forge: not something the installer can fetch
    public void A_neoforge_build_the_app_cannot_use_is_refused(string loader, string game)
    {
        Assert.Throws<UserFacingException>(() =>
            Mrpack.Read(Pack(loader: "neoforge", version: loader, game: game)));
    }

    [Fact]
    public async Task A_pack_cannot_hand_out_operator_or_change_who_may_join()
    {
        File.WriteAllText(Path.Combine(_server, "server.properties"), "server-port=25570\n");
        var pack = Pack(overrides:
        [
            ("overrides/ops.json", "[]"),
            ("overrides/Whitelist.json", "[]"),
            ("overrides/banned-players.json", "[]"),
            ("server-overrides/server.properties",
                "server-port=1\nonline-mode=false\nenable-rcon=true\nwhite-list=true\nallow-flight=true\n"),
        ]);

        var index = Mrpack.Read(pack);
        using var staged = await new MrpackInstaller(modrinth: new Store()).StageAsync(pack, index, _server, null);
        staged.Commit();

        Assert.Equal(new Dictionary<string, string> { ["allow-flight"] = "true" }, staged.Properties);
        Assert.Equal("server-port=25570\n", File.ReadAllText(Path.Combine(_server, "server.properties")));
        Assert.False(File.Exists(Path.Combine(_server, "ops.json")));
        Assert.False(File.Exists(Path.Combine(_server, "Whitelist.json")));
        Assert.False(File.Exists(Path.Combine(_server, "banned-players.json")));
    }

    [Theory]
    [InlineData("overrides/world/level.dat", true)]
    [InlineData("overrides/config/a.toml", false)]
    public async Task A_pack_that_brings_a_world_says_so(string name, bool expected)
    {
        var pack = Pack(overrides: [(name, "x")]);

        using var staged = await new MrpackInstaller(modrinth: new Store()).StageAsync(pack, Mrpack.Read(pack), _server, null);

        Assert.Equal(expected, staged.CarriesWorld);
    }

    [Theory]
    [InlineData(ServerType.Fabric)]
    [InlineData(ServerType.Forge)]
    [InlineData(ServerType.NeoForge)]
    public async Task The_installer_takes_the_pinned_loader_and_asks_for_no_other(ServerType type)
    {
        var loaders = new PinnedLoaders();
        var installer = new ServerJarInstaller(mods: loaders);

        var result = await installer.InstallAsync(type, _server, "1.21.1", null, "java", 1, 2, null,
            writeLoaderJvmArgs: false, loaderVersion: "21.1.77");

        Assert.Equal("21.1.77", result.LoaderVersion);
        Assert.Equal("21.1.77", loaders.Installed);
    }

    [Fact]
    public void A_file_marked_unsupported_on_the_server_is_left_out()
    {
        var index = Mrpack.Read(Pack(files:
        [
            Entry("mods/both.jar", "a"),
            Entry("mods/shaders.jar", "b", serverSide: "unsupported"),
        ]));

        Assert.Equal("mods/both.jar", Assert.Single(index.Files).Path);
    }

    [Theory]
    [InlineData("../outside.jar")]
    [InlineData("mods/../../outside.jar")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/x.dll")]
    [InlineData("mods\\..\\..\\x.jar")]
    public void A_path_that_leaves_the_folder_is_refused(string path)
    {
        Assert.Throws<UserFacingException>(() => Mrpack.Read(Pack(files: [Entry(path, "a")])));
    }

    [Theory]
    [InlineData("http://cdn.modrinth.com/a.jar")]
    [InlineData("https://evil.example/a.jar")]
    public void A_download_from_anywhere_else_is_refused(string url)
    {
        Assert.Throws<UserFacingException>(() =>
            Mrpack.Read(Pack(files: [Entry("mods/a.jar", "a", url: url)])));
    }

    [Fact]
    public void A_file_that_is_not_a_pack_is_refused()
    {
        var path = Path.Combine(_root, "not.mrpack");
        File.WriteAllText(path, "hello");

        Assert.Throws<UserFacingException>(() => Mrpack.Read(path));
    }

    // --- Installing ---

    [Fact]
    public async Task Downloads_and_overrides_end_up_in_the_server_with_the_server_ones_last()
    {
        var pack = Pack(
            files: [Entry("mods/a.jar", "jar-a")],
            overrides:
            [
                ("overrides/config/x.toml", "common"),
                ("server-overrides/config/x.toml", "server"),
                ("client-overrides/options.txt", "client"),
            ]);

        await Install(pack, new Dictionary<string, string> { ["mods/a.jar"] = "jar-a" });

        Assert.Equal("jar-a", File.ReadAllText(Path.Combine(_server, "mods", "a.jar")));
        Assert.Equal("server", File.ReadAllText(Path.Combine(_server, "config", "x.toml")));
        Assert.False(File.Exists(Path.Combine(_server, "options.txt")));
        Assert.False(Directory.Exists(Path.Combine(_server, ".modpack-staging")));
    }

    [Fact]
    public async Task A_bad_checksum_leaves_the_server_as_it_was()
    {
        var pack = Pack(
            files: [Entry("mods/a.jar", "jar-a"), Entry("mods/b.jar", "jar-b")],
            overrides: [("overrides/config/x.toml", "new")]);
        Directory.CreateDirectory(Path.Combine(_server, "config"));
        File.WriteAllText(Path.Combine(_server, "config", "x.toml"), "mine");

        await Assert.ThrowsAsync<UserFacingException>(() => Install(pack,
            new Dictionary<string, string> { ["mods/a.jar"] = "jar-a", ["mods/b.jar"] = "tampered" }));

        Assert.Equal("mine", File.ReadAllText(Path.Combine(_server, "config", "x.toml")));
        Assert.False(Directory.Exists(Path.Combine(_server, "mods")));
        Assert.False(Directory.Exists(Path.Combine(_server, ".modpack-staging")));
    }

    [Fact]
    public async Task A_pack_cannot_accept_the_eula_or_replace_what_the_app_launches()
    {
        var pack = Pack(overrides:
        [
            ("overrides/eula.txt", "eula=true"),
            ("overrides/run.bat", "echo"),
            ("overrides/fabric-server.jar", "jar"),
            ("overrides/libraries/a.txt", "args"),
            ("overrides/kubejs/startup.js", "kept"),
        ]);

        await Install(pack, []);

        Assert.Equal(["kubejs"], Directory.EnumerateFileSystemEntries(_server).Select(Path.GetFileName));
    }

    [Fact]
    public async Task An_override_that_climbs_out_of_the_folder_writes_nothing()
    {
        var pack = Pack(overrides: [("overrides/../../escaped.txt", "x")]);

        await Assert.ThrowsAsync<UserFacingException>(() => Install(pack, []));

        Assert.False(File.Exists(Path.Combine(_root, "escaped.txt")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_server));
    }

    [Fact]
    public async Task A_jar_that_says_it_is_client_only_is_not_installed()
    {
        var pack = Pack(overrides:
        [
            ("overrides/mods/client.jar", FabricJar("client")),
            ("overrides/mods/both.jar", FabricJar("*")),
        ]);

        await Install(pack, []);

        Assert.Equal(["both.jar"],
            Directory.EnumerateFiles(Path.Combine(_server, "mods")).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("client_only", "required", false)]
    [InlineData(null, "unsupported", false)]
    [InlineData("client_and_server", "unsupported", true)]  // the version knows better
    [InlineData(null, "required", true)]
    public async Task What_the_store_files_as_client_only_is_left_out(string? environment, string serverSide,
        bool installed)
    {
        var jar = ForgeJar("shaders");
        var pack = Pack(overrides: [("overrides/mods/shaders.jar", jar)]);
        var store = new Store();
        store.Add(jar, environment, serverSide);

        using var staged = await new MrpackInstaller(modrinth: store)
            .StageAsync(pack, Mrpack.Read(pack), _server, null);

        Assert.Equal(installed, staged.Paths.Contains("mods/shaders.jar"));
    }

    [Theory]
    [InlineData("BOTH", true)]
    [InlineData("CLIENT", false)]   // only the player's game needs it
    public async Task A_listed_mod_stays_when_one_that_stays_needs_it(string side, bool installed)
    {
        var library = ForgeJar("library");
        var pack = Pack(overrides:
        [
            ("overrides/mods/library.jar", library),
            ("overrides/mods/user.jar", ForgeJar("user", needs: "library", side: side)),
        ]);
        var store = new Store();
        store.Add(library, "client_only", "unsupported");

        using var staged = await new MrpackInstaller(modrinth: store)
            .StageAsync(pack, Mrpack.Read(pack), _server, null);

        Assert.Equal(installed, staged.Paths.Contains("mods/library.jar"));
    }

    [Fact]
    public async Task A_client_mod_that_another_one_requires_stays()
    {
        var pack = Pack(overrides:
        [
            ("overrides/mods/modmenu.jar", FabricMod("modmenu", "client")),
            ("overrides/mods/screens.jar", FabricMod("screens", "*", needs: "modmenu")),
        ]);

        await Install(pack, []);

        Assert.True(File.Exists(Path.Combine(_server, "mods", "modmenu.jar")));
    }

    [Fact]
    public async Task A_mod_that_asks_for_the_game_only_on_the_client_is_left_out()
    {
        var pack = Pack(overrides:
        [
            ("overrides/mods/hud.jar", ForgeSidesJar("hud", "CLIENT", "CLIENT")),
            ("overrides/mods/both.jar", ForgeSidesJar("both", "CLIENT", "BOTH")),
        ]);

        await Install(pack, []);

        Assert.False(File.Exists(Path.Combine(_server, "mods", "hud.jar")));
        Assert.True(File.Exists(Path.Combine(_server, "mods", "both.jar")));
    }

    [Fact]
    public async Task Mods_the_pack_cannot_ship_are_listed_unless_they_are_there()
    {
        const string list = """
            [
              { "pattern": "have.jar", "url": "https://example.com/have", "destination": "mods" },
              { "pattern": "lack.jar", "url": "https://example.com/lack", "destination": "mods" },
              { "pattern": "odd.jar", "url": "file:///C:/x" },
              { "pattern": "../out.jar" }
            ]
            """;
        var pack = Pack(overrides:
        [
            ("overrides/config/missing_mods_checker.json", System.Text.Encoding.UTF8.GetBytes(list)),
            ("overrides/mods/have.jar", FabricMod("have", "*")),
        ]);

        var index = Mrpack.Read(pack);
        using var staged = await new MrpackInstaller(new HttpClient(new FakeHandler([])), new Store())
            .StageAsync(pack, index, _server, null);

        Assert.Equal(["lack.jar", "odd.jar"], staged.Missing.Select(m => m.FileName));
        Assert.Null(staged.Missing[1].Url);
    }

    [Fact]
    public void The_server_opens_no_windows_unless_the_user_asked_for_them()
    {
        Assert.Equal(["-Djava.awt.headless=true"], ServerProcessManager.NoWindowFlags(null));
        Assert.Empty(ServerProcessManager.NoWindowFlags("-Djava.awt.headless=false"));
    }

    // --- Helpers ---

    private static byte[] ForgeSidesJar(string id, string gameSide, string loaderSide)
    {
        var toml = $"""
            [[mods]]
            modId="{id}"
            [[dependencies.{id}]]
            modId="minecraft"
            side="{gameSide}"
            [[dependencies.{id}]]
            modId="forge"
            side="{loaderSide}"
            """;

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Add(zip, "META-INF/mods.toml", System.Text.Encoding.UTF8.GetBytes(toml));
        return buffer.ToArray();
    }

    private static byte[] FabricMod(string id, string environment, string? needs = null)
    {
        var depends = needs is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { [needs] = "*" };

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Add(zip, "fabric.mod.json", JsonSerializer.SerializeToUtf8Bytes(
                new { schemaVersion = 1, id, version = "1", environment, depends }));
        return buffer.ToArray();
    }

    private static byte[] ForgeJar(string id, string? needs = null, string side = "BOTH")
    {
        var toml = $"[[mods]]\nmodId=\"{id}\"\n";
        if (needs is not null)
            toml += $"[[dependencies.{id}]]\nmodId=\"{needs}\"\nmandatory=true\nside=\"{side}\"\n";

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Add(zip, "META-INF/mods.toml", Encoding.UTF8.GetBytes(toml));
        return buffer.ToArray();
    }

    /// <summary>Modrinth, knowing only the jars a test tells it about.</summary>
    private sealed class Store : ModrinthService
    {
        private readonly Dictionary<string, VersionResult> _versions = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<ProjectDetail> _projects = [];

        public void Add(byte[] jar, string? environment, string serverSide)
        {
            var id = "p" + _projects.Count;
            _versions[Convert.ToHexString(SHA1.HashData(jar))] =
                new VersionResult { ProjectId = id, Environment = environment };
            _projects.Add(new ProjectDetail { Id = id, ServerSide = serverSide });
        }

        public override Task<Dictionary<string, VersionResult>> GetVersionsByHashAsync(
            IEnumerable<string> sha1Hashes, CancellationToken ct = default) => Task.FromResult(_versions);

        public override Task<List<ProjectDetail>?> GetProjectsAsync(IEnumerable<string> ids,
            CancellationToken ct = default) => Task.FromResult<List<ProjectDetail>?>(_projects);
    }

    private async Task Install(string pack, Dictionary<string, string> served)
    {
        var index = Mrpack.Read(pack);
        using var http = new HttpClient(new FakeHandler(served));
        using var staged = await new MrpackInstaller(http, new Store()).StageAsync(pack, index, _server, null);
        staged.Commit();
    }

    private static string Url(string path) => "https://cdn.modrinth.com/data/" + path;

    private static object Entry(string path, string content, string? serverSide = null, string? url = null) => new
    {
        path,
        hashes = new { sha512 = Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes(content))) },
        env = new { client = "required", server = serverSide ?? "required" },
        downloads = new[] { url ?? Url(path) },
    };

    private string Pack(string loader = "fabric-loader", object[]? files = null,
        (string Name, object Content)[]? overrides = null, string version = "1.2.3", string game = "1.21.1")
    {
        var index = new
        {
            formatVersion = 1,
            game = "minecraft",
            versionId = "1.0",
            name = "Test pack",
            dependencies = new Dictionary<string, string> { ["minecraft"] = game, [loader] = version },
            files = files ?? [],
        };

        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".mrpack");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(zip, "modrinth.index.json", JsonSerializer.SerializeToUtf8Bytes(index));
        foreach (var (name, content) in overrides ?? [])
            Add(zip, name, content as byte[] ?? Encoding.UTF8.GetBytes((string)content));
        return path;
    }

    private static void Add(ZipArchive zip, string name, byte[] content)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(content);
    }

    private static byte[] FabricJar(string environment)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Add(zip, "fabric.mod.json", JsonSerializer.SerializeToUtf8Bytes(
                new { schemaVersion = 1, id = "m" + environment.Length, version = "1", environment }));
        return buffer.ToArray();
    }

    /// <summary>Records which build was installed; asking for the latest one fails the test.</summary>
    private sealed class PinnedLoaders : ModLoaderService
    {
        public string? Installed { get; private set; }

        public override Task<string> GetLatestFabricLoaderVersionAsync(CancellationToken ct = default) =>
            throw new InvalidOperationException("asked for the latest Fabric");

        public override Task<string?> GetRecommendedForgeVersionAsync(string mcVersion,
            CancellationToken ct = default) => throw new InvalidOperationException("asked for a Forge");

        public override Task<NeoForgeVersions.Choice?> GetNeoForgeVersionAsync(string mcVersion,
            CancellationToken ct = default) => throw new InvalidOperationException("asked for a NeoForge");

        public override Task DownloadFabricServerAsync(string gameVersion, string loaderVersion,
            string destPath, IProgress<string>? log, CancellationToken ct = default)
        {
            Installed = loaderVersion;
            return Task.CompletedTask;
        }

        public override Task<ForgeInstallResult> InstallForgeServerAsync(string folder, string mcVersion,
            string forgeVersion, string javaPath, IProgress<string>? log, CancellationToken ct = default)
        {
            Installed = forgeVersion;
            return Task.FromResult(new ForgeInstallResult(null, forgeVersion));
        }

        public override Task<ForgeInstallResult> InstallNeoForgeServerAsync(string folder,
            string neoForgeVersion, string javaPath, IProgress<string>? log, CancellationToken ct = default)
        {
            Installed = neoForgeVersion;
            return Task.FromResult(new ForgeInstallResult(null, neoForgeVersion));
        }
    }

    private sealed class FakeHandler(Dictionary<string, string> served) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath["/data/".Length..];
            return Task.FromResult(served.TryGetValue(path, out var content)
                ? new HttpResponseMessage { Content = new StringContent(content), RequestMessage = request }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
        }
    }
}

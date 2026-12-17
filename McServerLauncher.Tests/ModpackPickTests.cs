using System.IO.Compression;
using System.Text;
using System.Text.Json;
using McServerLauncher.Models;
using McServerLauncher.Models.Modrinth;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// What the "from a modpack" flow knows before it creates anything: the search, the versions on
/// offer, what the pack file says it lacks, and the list kept for later.
/// </summary>
public class ModpackPickTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pick-" + Guid.NewGuid().ToString("N"));

    public ModpackPickTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    // --- The web page a pack points at ---

    [Theory]
    [InlineData("https://www.curseforge.com/minecraft/mc-mods/x/download/1", true)]
    [InlineData("https://curseforge.com/minecraft/mc-mods/x", true)]
    [InlineData("http://www.curseforge.com/minecraft/mc-mods/x", false)]
    [InlineData("https://evil.example.com/www.curseforge.com", false)]
    [InlineData("https://www.curseforge.com.evil.example/x", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("not a url", false)]
    public void Only_a_curseforge_page_over_https_is_ever_opened(string url, bool allowed)
    {
        Assert.Equal(allowed, MissingList.WebPage(url) is not null);
    }

    // --- The list kept for later ---

    [Fact]
    public void The_list_comes_back_without_what_was_put_in_place_meanwhile()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "s")).FullName;
        PendingFiles.Save(folder,
        [
            new MissingFile("mods", "a.jar", "https://www.curseforge.com/a"),
            new MissingFile("mods", "b.jar", "https://www.curseforge.com/b"),
            new MissingFile("resourcepacks", "c.zip", null),
        ]);
        Directory.CreateDirectory(Path.Combine(folder, "mods"));
        File.WriteAllText(Path.Combine(folder, "mods", "b.jar"), "x");

        var left = PendingFiles.Load(folder);

        Assert.Equal(["a.jar", "c.zip"], left.Select(f => f.FileName));
    }

    [Fact]
    public void An_empty_list_removes_the_file()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "s")).FullName;
        PendingFiles.Save(folder, [new MissingFile("mods", "a.jar", null)]);

        PendingFiles.Save(folder, []);

        Assert.False(File.Exists(Path.Combine(folder, PendingFiles.FileName)));
    }

    [Fact]
    public void A_list_edited_on_disk_is_checked_like_a_pack_is()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "s")).FullName;
        File.WriteAllText(Path.Combine(folder, PendingFiles.FileName), """
            [
              { "Folder": "mods", "FileName": "ok.jar", "Url": "https://example.com/not-curseforge" },
              { "Folder": "..", "FileName": "x.jar", "Url": null },
              { "Folder": "mods", "FileName": "..\\..\\evil.dll", "Url": null }
            ]
            """);

        var left = Assert.Single(PendingFiles.Load(folder));

        Assert.Equal("ok.jar", left.FileName);
        Assert.Null(left.Url);
    }

    [Fact]
    public void A_broken_list_is_the_same_as_none()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "s")).FullName;
        File.WriteAllText(Path.Combine(folder, PendingFiles.FileName), "{ nonsense");

        Assert.Empty(PendingFiles.Load(folder));
    }

    // --- What the pack file says before anything is created ---

    [Fact]
    public async Task The_preview_lists_what_the_pack_lacks_and_counts_mods_modrinth_does_not_know()
    {
        const string list = """
            [
              { "pattern": "have.jar", "url": "https://www.curseforge.com/h", "destination": "mods" },
              { "pattern": "lack.jar", "url": "https://www.curseforge.com/l", "destination": "mods" },
              { "pattern": "pack.zip", "url": "https://www.curseforge.com/p", "destination": "resourcepacks" }
            ]
            """;
        var known = Encoding.UTF8.GetBytes("known");
        var unknown = Encoding.UTF8.GetBytes("unknown");
        var pack = Pack(
            ("overrides/config/missing_mods_checker.json", Encoding.UTF8.GetBytes(list)),
            ("overrides/mods/have.jar", known),
            ("overrides/mods/other.jar", unknown));

        var preview = await new MrpackInstaller(modrinth: new Knows(known)).PreviewAsync(pack, Mrpack.Read(pack));

        // The resource pack is left out: a server never loads one.
        Assert.Equal("lack.jar", Assert.Single(preview.Missing).FileName);
        Assert.Equal(1, preview.UnknownMods);
        Assert.False(preview.CarriesWorld);
    }

    [Fact]
    public async Task Mods_nobody_has_heard_of_are_all_counted()
    {
        var pack = Pack(("overrides/mods/a.jar", Encoding.UTF8.GetBytes("a")),
            ("overrides/mods/b.jar", Encoding.UTF8.GetBytes("b")));

        var preview = await new MrpackInstaller(modrinth: new Knows()).PreviewAsync(pack, Mrpack.Read(pack));

        Assert.Equal(2, preview.UnknownMods);
    }

    [Fact]
    public async Task The_checker_mod_that_halts_a_server_is_not_installed()
    {
        var server = Directory.CreateDirectory(Path.Combine(_root, "srv")).FullName;
        var pack = Pack(
            ("overrides/mods/missingmodschecker-forge-1.0.2-1.20.1.jar", Encoding.UTF8.GetBytes("a")),
            ("overrides/mods/missing_mods_checker-fabric.jar", Encoding.UTF8.GetBytes("b")),
            ("overrides/mods/other.jar", Encoding.UTF8.GetBytes("c")));

        using var staged = await new MrpackInstaller(modrinth: new Knows()).StageAsync(pack, Mrpack.Read(pack), server, null);
        staged.Commit();

        Assert.Equal(["other.jar"], Directory.GetFiles(Path.Combine(server, "mods")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_pack_with_a_world_says_so_before_it_is_created()
    {
        var pack = Pack(("overrides/world/level.dat", Encoding.UTF8.GetBytes("x")));

        var preview = await new MrpackInstaller(modrinth: new Knows()).PreviewAsync(pack, Mrpack.Read(pack));

        Assert.True(preview.CarriesWorld);
        Assert.Equal(0, preview.UnknownMods);
    }

    // --- Bringing in the files by hand ---

    [Fact]
    public void A_file_is_taken_only_once_it_has_stopped_growing_and_goes_where_the_pack_says()
    {
        var (server, downloads) = Folders();
        var assistant = Assistant(server, downloads, new MissingFile("mods", "a.jar", null),
            new MissingFile("resourcepacks", "b.zip", null));
        File.WriteAllBytes(Path.Combine(downloads, "a.jar"), Zip());
        File.WriteAllBytes(Path.Combine(downloads, "b.zip"), Zip());

        Assert.Empty(assistant.Collect());                 // just seen
        var placed = assistant.Collect();                  // same size twice

        Assert.Equal(["a.jar", "b.zip"], placed.Select(f => f.FileName));
        Assert.True(File.Exists(Path.Combine(server, "mods", "a.jar")));
        Assert.True(File.Exists(Path.Combine(server, "resourcepacks", "b.zip")));
        Assert.False(File.Exists(Path.Combine(downloads, "a.jar")));
        Assert.Equal(2, assistant.Placed);
        Assert.Null(assistant.Next);
        Assert.False(File.Exists(Path.Combine(server, PendingFiles.FileName)));
    }

    [Fact]
    public void Only_the_exact_name_the_pack_asked_for_is_taken()
    {
        var (server, downloads) = Folders();
        var assistant = Assistant(server, downloads, new MissingFile("mods", "wanted.jar", null));
        File.WriteAllBytes(Path.Combine(downloads, "wanted (1).jar"), Zip());
        File.WriteAllBytes(Path.Combine(downloads, "other.jar"), Zip());
        File.WriteAllBytes(Path.Combine(downloads, "wanted.jar.crdownload"), Zip());

        assistant.Collect();
        Assert.Empty(assistant.Collect());

        Assert.Equal("wanted.jar", assistant.Next!.FileName);
        Assert.True(File.Exists(Path.Combine(downloads, "other.jar")));
    }

    [Fact]
    public void A_download_that_is_not_a_zip_is_left_where_it_is()
    {
        var (server, downloads) = Folders();
        var assistant = Assistant(server, downloads, new MissingFile("mods", "a.jar", null));
        File.WriteAllText(Path.Combine(downloads, "a.jar"), "<html>an error page</html>");

        assistant.Collect();
        Assert.Empty(assistant.Collect());

        Assert.True(File.Exists(Path.Combine(downloads, "a.jar")));
        Assert.False(File.Exists(Path.Combine(server, "mods", "a.jar")));
    }

    [Fact]
    public void A_file_already_in_the_server_is_never_overwritten()
    {
        var (server, downloads) = Folders();
        Directory.CreateDirectory(Path.Combine(server, "mods"));
        File.WriteAllText(Path.Combine(server, "mods", "a.jar"), "mine");
        var assistant = Assistant(server, downloads, new MissingFile("mods", "a.jar", null));
        File.WriteAllBytes(Path.Combine(downloads, "a.jar"), Zip());

        assistant.Collect();

        Assert.Equal("mine", File.ReadAllText(Path.Combine(server, "mods", "a.jar")));
        Assert.Empty(assistant.Remaining);
    }

    [Fact]
    public void What_is_left_is_remembered_in_the_server_folder()
    {
        var (server, downloads) = Folders();
        var assistant = Assistant(server, downloads, new MissingFile("mods", "a.jar", null),
            new MissingFile("mods", "b.jar", null));
        File.WriteAllBytes(Path.Combine(downloads, "a.jar"), Zip());

        assistant.Collect();
        assistant.Collect();

        Assert.Equal(["b.jar"], PendingFiles.Load(server).Select(f => f.FileName));
    }

    private (string Server, string Downloads) Folders() =>
        (Directory.CreateDirectory(Path.Combine(_root, "srv")).FullName,
         Directory.CreateDirectory(Path.Combine(_root, "dl")).FullName);

    private static MissingFilesAssistant Assistant(string server, string downloads, params MissingFile[] files) =>
        new(server, files, downloads);

    private static byte[] Zip()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Add(zip, "x.txt", Encoding.UTF8.GetBytes("x"));
        return buffer.ToArray();
    }

    // --- The catalogue ---

    [Fact]
    public async Task Versions_are_finished_releases_first_and_only_those_with_a_pack_file()
    {
        var catalog = new ModpackCatalog(new Listing(
        [
            Version("beta", "2.0-beta", "beta", "2026-03-01", "fabric", "p.mrpack"),
            Version("old", "1.0", "release", "2026-01-01", "fabric", "p.mrpack"),
            Version("new", "1.1", "release", "2026-02-01", "forge", "p.mrpack"),
            Version("quilt", "1.2", "release", "2026-02-15", "quilt", "p.mrpack"),
            Version("zip", "1.3", "release", "2026-02-20", "fabric", "p.zip"),
        ]));

        var versions = await catalog.VersionsAsync("proj");

        Assert.Equal(["new", "old", "beta"], versions.Select(v => v.VersionId));
        Assert.Contains("Forge", versions[0].Summary);
    }

    [Fact]
    public async Task A_search_keeps_only_the_loaders_the_app_installs()
    {
        var catalog = new ModpackCatalog(new Listing([])
        {
            Hits = [new ProjectResult { ProjectId = "a", Title = "A", Categories = ["quilt", "fabric", "adventure"] }]
        });

        var hit = Assert.Single(await catalog.SearchAsync(" a "));

        Assert.Equal(["fabric"], hit.Loaders);
    }

    [Fact]
    public async Task A_search_that_fails_says_so_instead_of_showing_an_empty_list()
    {
        var catalog = new ModpackCatalog(new Listing([]) { Hits = null });

        await Assert.ThrowsAsync<UserFacingException>(() => catalog.SearchAsync("a"));
    }

    // --- A pack added to a server that exists ---

    [Fact]
    public async Task Only_a_pack_for_the_servers_loader_and_game_is_offered()
    {
        var catalog = new ModpackCatalog(new Listing(
        [
            Version("fabric", "1.0", "release", "2026-01-01", "fabric", "p.mrpack"),
            Version("forge", "1.1", "release", "2026-02-01", "forge", "p.mrpack"),
        ]));

        var fits = await catalog.VersionsAsync("proj", new PackTarget(ServerType.Fabric, "1.20.1"));
        var otherGame = await catalog.VersionsAsync("proj", new PackTarget(ServerType.Fabric, "1.21"));

        Assert.Equal(["fabric"], fits.Select(v => v.VersionId));
        Assert.Empty(otherGame);
    }

    [Fact]
    public void A_file_fits_only_the_server_it_was_made_for()
    {
        var index = Mrpack.Read(Pack());

        Assert.True(new PackTarget(ServerType.Fabric, "1.20.1").Fits(index));
        Assert.False(new PackTarget(ServerType.Forge, "1.20.1").Fits(index));
        Assert.False(new PackTarget(ServerType.Fabric, "1.19.4").Fits(index));
    }

    [Fact]
    public async Task What_the_server_has_stays_and_what_the_pack_replaces_is_kept_aside()
    {
        var server = Directory.CreateDirectory(Path.Combine(_root, "srv")).FullName;
        Directory.CreateDirectory(Path.Combine(server, "mods"));
        File.WriteAllText(Path.Combine(server, "mods", "mine.jar"), "mine");
        File.WriteAllText(Path.Combine(server, "mods", "same.jar"), "old");
        var pack = Pack(("overrides/mods/same.jar", Encoding.UTF8.GetBytes("new")),
            ("overrides/mods/other.jar", Encoding.UTF8.GetBytes("o")));
        var into = new PackIntoServer(new MrpackInstaller(modrinth: new Knows()));

        using var prepared = await into.PrepareAsync(server, ServerType.Fabric, pack, Mrpack.Read(pack), null);
        Assert.Equal(["same.jar"], prepared.ReplacedMods);
        Assert.Equal(1, prepared.KeptMods);
        Assert.True(prepared.HasConflicts);
        into.Apply(prepared);

        Assert.Equal("mine", File.ReadAllText(Path.Combine(server, "mods", "mine.jar")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(server, "mods", "same.jar")));
        var backup = Directory.GetFiles(Path.Combine(server, PackIntoServer.BackupFolder), "same.jar",
            SearchOption.AllDirectories);
        Assert.Equal("old", File.ReadAllText(Assert.Single(backup)));
    }

    [Fact]
    public async Task Another_version_of_a_mod_the_server_has_counts_as_the_same_mod()
    {
        var server = Directory.CreateDirectory(Path.Combine(_root, "srv")).FullName;
        Directory.CreateDirectory(Path.Combine(server, "mods"));
        File.WriteAllBytes(Path.Combine(server, "mods", "lib-1.0.jar"), FabricJar("lib"));
        var pack = Pack(("overrides/mods/lib-2.0.jar", FabricJar("lib")));
        var into = new PackIntoServer(new MrpackInstaller(modrinth: new Knows()));

        using var prepared = await into.PrepareAsync(server, ServerType.Fabric, pack, Mrpack.Read(pack), null);
        into.Apply(prepared);

        Assert.Equal(["lib-1.0.jar"], prepared.ReplacedMods);
        Assert.Equal(["lib-2.0.jar"], Directory.GetFiles(Path.Combine(server, "mods")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task The_servers_own_world_is_never_written_over()
    {
        var server = Directory.CreateDirectory(Path.Combine(_root, "srv")).FullName;
        Directory.CreateDirectory(Path.Combine(server, "world"));
        File.WriteAllText(Path.Combine(server, "world", "level.dat"), "mine");
        var pack = Pack(("overrides/world/level.dat", Encoding.UTF8.GetBytes("theirs")),
            ("overrides/mods/a.jar", Encoding.UTF8.GetBytes("a")));
        var into = new PackIntoServer(new MrpackInstaller(modrinth: new Knows()));

        using var prepared = await into.PrepareAsync(server, ServerType.Fabric, pack, Mrpack.Read(pack), null);
        into.Apply(prepared);

        Assert.True(prepared.SkipsWorld);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(server, "world", "level.dat")));
        Assert.True(File.Exists(Path.Combine(server, "mods", "a.jar")));
    }

    [Fact]
    public async Task A_pack_that_changes_nothing_of_the_servers_has_no_conflicts()
    {
        var server = Directory.CreateDirectory(Path.Combine(_root, "srv")).FullName;
        var pack = Pack(("overrides/mods/a.jar", Encoding.UTF8.GetBytes("a")));
        var into = new PackIntoServer(new MrpackInstaller(modrinth: new Knows()));

        using var prepared = await into.PrepareAsync(server, ServerType.Fabric, pack, Mrpack.Read(pack), null);

        Assert.False(prepared.HasConflicts);
    }

    private static byte[] FabricJar(string id)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Add(zip, "fabric.mod.json", Encoding.UTF8.GetBytes($"{{\"schemaVersion\":1,\"id\":\"{id}\",\"version\":\"1\"}}"));
        return buffer.ToArray();
    }

    // --- helpers ---

    private static VersionResult Version(string id, string number, string type, string date, string loader,
        string file) => new()
        {
            Id = id,
            VersionNumber = number,
            VersionType = type,
            DatePublished = DateTimeOffset.Parse(date),
            GameVersions = ["1.20.1"],
            Loaders = [loader],
            Files = [new VersionFile { Filename = file, Url = "https://cdn.modrinth.com/" + file, Primary = true }],
        };

    private string Pack(params (string Name, byte[] Content)[] entries)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".mrpack");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(zip, "modrinth.index.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            formatVersion = 1,
            game = "minecraft",
            versionId = "1.0",
            name = "Test pack",
            dependencies = new Dictionary<string, string> { ["minecraft"] = "1.20.1", ["fabric-loader"] = "0.15.0" },
            files = Array.Empty<object>(),
        }));
        foreach (var (name, content) in entries) Add(zip, name, content);
        return path;
    }

    private static void Add(ZipArchive zip, string name, byte[] content)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(content);
    }

    /// <summary>Modrinth, recognising only the jars it is given; with none, it answers as a failed request does.</summary>
    private sealed class Knows(params byte[][] jars) : ModrinthService
    {
        public override Task<Dictionary<string, VersionResult>> GetVersionsByHashAsync(
            IEnumerable<string> sha1Hashes, CancellationToken ct = default) =>
            Task.FromResult(jars.ToDictionary(
                j => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(j)).ToLowerInvariant(),
                _ => new VersionResult()));
    }

    private sealed class Listing(List<VersionResult> versions) : ModrinthService
    {
        public List<ProjectResult>? Hits { get; init; } = [];

        public override Task<SearchResponse?> SearchModpacksAsync(string query, int offset = 0, int limit = 20,
            string? loader = null, string? gameVersion = null, CancellationToken ct = default) =>
            Task.FromResult(Hits is null ? null : new SearchResponse { Hits = Hits });

        public override Task<List<VersionResult>?> GetModpackVersionsAsync(string projectId,
            CancellationToken ct = default) => Task.FromResult<List<VersionResult>?>(versions);
    }
}

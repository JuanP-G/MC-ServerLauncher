using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Random and hostile input against everything a modpack touches. Each test runs many rounds from a
/// fixed seed, so a failure repeats: the message says which round.
/// </summary>
public class ModpackFuzzTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fuzz-" + Guid.NewGuid().ToString("N"));

    public ModpackFuzzTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    // ---------------------------------------------------------------- names a pack might use

    private static readonly string[] Hostile =
    [
        "../evil.jar", "..\\evil.jar", "mods/../../evil.jar", "/abs/evil.jar", "C:/Windows/evil.jar",
        "C:\\Windows\\evil.jar", "mods/./a.jar", "mods//a.jar", "mods\\a.jar", "mods/a.jar ", "mods/a.jar.",
        "mods/CON", "mods/NUL.jar", "mods/aux.txt", "mods/a:b.jar", "mods/a?.jar", "mods/a*.jar",
        "mods/a<b>.jar", "mods/\u202Egnp.jar", "mods/a\0b.jar", "libraries/x/y.jar", "Libraries/x.jar",
        ".modpack-staging/x", ".MODPACK-STAGING/x", "eula.txt", "EULA.TXT", "ops.json", "whitelist.json",
        "banned-players.json", "user_jvm_args.txt", "run.bat", "start.sh", "server.jar", "fabric-server.jar",
        "server.properties", "world/level.dat", "World/Level.dat", "config/a.toml", "mods/" + new string('a', 300) + ".jar",
        "", " ", "/", "\\", "..", ".", "mods/", "con/x", "mods/.hidden.jar", "mods/ünï.jar",
    ];

    private static string RandomName(Random r)
    {
        if (r.Next(3) == 0) return Hostile[r.Next(Hostile.Length)];
        var folder = new[] { "mods", "config", "kubejs", "defaultconfigs", "scripts", "world", "datapacks", "" }[r.Next(8)];
        var name = new string(Enumerable.Range(0, r.Next(1, 12)).Select(_ => "abcdefgh-_.0123"[r.Next(15)]).ToArray());
        var ext = new[] { ".jar", ".toml", ".json", ".txt", ".dat", "" }[r.Next(6)];
        return (folder.Length == 0 ? "" : folder + "/") + name + ext;
    }

    // ---------------------------------------------------------------- reading a pack

    [Fact]
    public void A_pack_file_of_random_bytes_is_refused_politely()
    {
        var r = new Random(1);
        for (var round = 0; round < 300; round++)
        {
            var path = Path.Combine(_root, $"junk{round}.mrpack");
            var bytes = new byte[r.Next(0, 4000)];
            r.NextBytes(bytes);
            if (round % 3 == 0 && bytes.Length > 4) (bytes[0], bytes[1], bytes[2], bytes[3]) = (0x50, 0x4B, 3, 4);
            File.WriteAllBytes(path, bytes);

            AssertOnlyPoliteFailure(() => Mrpack.Read(path), $"round {round}");
        }
    }

    [Fact]
    public void An_index_with_random_values_in_random_places_is_refused_politely()
    {
        var r = new Random(2);
        for (var round = 0; round < 600; round++)
        {
            var json = RandomIndex(r);
            var path = Path.Combine(_root, $"idx{round}.mrpack");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var s = zip.CreateEntry("modrinth.index.json").Open();
                s.Write(json);
            }

            AssertOnlyPoliteFailure(() => Mrpack.Read(path), $"round {round}: {Encoding.UTF8.GetString(json)}");
        }
    }

    private static byte[] RandomIndex(Random r)
    {
        object? Junk() => r.Next(9) switch
        {
            0 => null,
            1 => true,
            2 => r.Next(),
            3 => long.MaxValue,
            4 => 1e300,
            5 => "",
            6 => new string('x', r.Next(0, 70)),
            7 => new object[] { r.Next(), "a", null! },
            _ => new Dictionary<string, object?> { ["a"] = r.Next() },
        };

        var good = new Dictionary<string, object?>
        {
            ["formatVersion"] = 1,
            ["game"] = "minecraft",
            ["versionId"] = "1.0",
            ["name"] = "P",
            ["dependencies"] = new Dictionary<string, object?>
            {
                ["minecraft"] = new[] { "1.20.1", "1.21", "26.1", "1.7.10" }[r.Next(4)],
                [new[] { "fabric-loader", "forge", "neoforge", "quilt-loader", "x" }[r.Next(5)]] =
                    new[] { "0.15.0", "47.2.0", "21.1.5", "..", "a/b", "1.0\\2" }[r.Next(6)],
            },
            ["files"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["path"] = RandomName(r),
                    ["hashes"] = new Dictionary<string, object?> { ["sha512"] = r.Next(4) == 0 ? "" : "ab" },
                    ["downloads"] = new[]
                    {
                        new[] { "https://cdn.modrinth.com/a.jar", "http://cdn.modrinth.com/a.jar",
                            "https://evil.example/a.jar", "file:///c:/x", "ftp://x/y", "https://cdn.modrinth.com.evil.example/x" }[r.Next(6)]
                    },
                    ["env"] = new Dictionary<string, object?> { ["server"] = new[] { "required", "unsupported", "x" }[r.Next(3)] },
                },
            },
        };

        // Break up to three things at random.
        for (var i = r.Next(0, 4); i > 0; i--)
        {
            var keys = good.Keys.ToList();
            var key = keys[r.Next(keys.Count)];
            if (r.Next(4) == 0) good.Remove(key);
            else good[key] = Junk();
        }

        // Sometimes break the JSON itself.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(good);
        if (r.Next(6) == 0 && bytes.Length > 3) Array.Resize(ref bytes, r.Next(1, bytes.Length));
        return bytes;
    }

    private static void AssertOnlyPoliteFailure(Action action, string context)
    {
        try
        {
            action();
        }
        catch (UserFacingException)
        {
            // What a person can be told.
        }
        catch (Exception ex)
        {
            Assert.Fail($"{context}\nexpected a UserFacingException, got {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- the list of missing files

    [Fact]
    public void A_missing_list_of_random_json_never_throws_and_only_names_safe_mods()
    {
        var r = new Random(3);
        for (var round = 0; round < 800; round++)
        {
            var entries = Enumerable.Range(0, r.Next(0, 6)).Select(_ => new Dictionary<string, object?>
            {
                ["displayName"] = r.Next(3) == 0 ? null : "x",
                ["pattern"] = Hostile[r.Next(Hostile.Length)],
                ["url"] = new[] { "https://www.curseforge.com/a", "http://www.curseforge.com/a", "javascript:alert(1)",
                    "https://curseforge.com.evil.example/", "", null, "file:///c:/x" }[r.Next(7)],
                ["destination"] = new[] { "mods", "Mods", "resourcepacks", "../mods", "mods/..", "config", null, "" }[r.Next(8)],
            }).ToList();
            var json = r.Next(5) == 0 ? "not json {" : JsonSerializer.Serialize(entries);

            var list = MissingList.Parse(json, (_, _) => false);

            foreach (var f in list)
            {
                Assert.Equal("mods", f.Folder);
                Assert.True(AtomicDownload.IsSafeFileName(f.FileName), $"round {round}: {f.FileName}");
                Assert.True(f.Url is null || MissingList.WebPage(f.Url) is not null, $"round {round}: {f.Url}");
            }
        }
    }

    [Fact]
    public void A_pending_file_of_random_content_loads_as_nothing_or_as_safe_entries()
    {
        var r = new Random(4);
        var folder = Directory.CreateDirectory(Path.Combine(_root, "pend")).FullName;
        for (var round = 0; round < 300; round++)
        {
            var bytes = new byte[r.Next(0, 600)];
            r.NextBytes(bytes);
            var text = r.Next(2) == 0
                ? Encoding.UTF8.GetString(bytes)
                : JsonSerializer.Serialize(new[] { new MissingFile("mods", Hostile[r.Next(Hostile.Length)], "https://evil.example") });
            File.WriteAllText(Path.Combine(folder, PendingFiles.FileName), text);

            foreach (var f in PendingFiles.Load(folder))
            {
                Assert.True(AtomicDownload.IsSafeFileName(f.FileName));
                Assert.True(f.Url is null || MissingList.WebPage(f.Url) is not null);
            }
        }
    }

    // ---------------------------------------------------------------- writing a pack into a server

    [Fact]
    public async Task A_random_pack_never_writes_outside_the_server_and_never_loses_a_file()
    {
        int applied = 0, refused = 0;
        for (var round = 0; round < 120; round++)
        {
            var r = new Random(1000 + round);
            var sandbox = Directory.CreateDirectory(Path.Combine(_root, "r" + round)).FullName;
            var server = Directory.CreateDirectory(Path.Combine(sandbox, "server")).FullName;
            var outside = Directory.CreateDirectory(Path.Combine(sandbox, "outside")).FullName;
            File.WriteAllText(Path.Combine(outside, "canary.txt"), "canary");
            File.WriteAllText(Path.Combine(sandbox, "evil.jar"), "canary");
            File.WriteAllText(Path.Combine(sandbox, "server-sibling.txt"), "canary");

            // What the server has: some mods (one maybe sharing a name with the pack's), a world, a config.
            var mine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Mine(string rel, string content)
            {
                var full = Path.Combine(server, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, content);
                mine[rel.Replace('\\', '/')] = content;
            }

            for (var i = 0; i < r.Next(0, 8); i++) Mine($"mods/mine{i}.jar", "mine" + i);
            Mine("world/level.dat", "myworld");
            Mine("world/region/r.0.0.mca", "region");
            Mine("eula.txt", "eula=true");
            Mine("server.properties", "server-port=25599");
            if (r.Next(2) == 0) Mine("config/shared.toml", "mine");
            if (r.Next(2) == 0) Mine("ops.json", "[]");

            var entries = new List<(string, byte[])>();
            for (var i = 0; i < r.Next(0, 25); i++)
                entries.Add(("overrides/" + RandomName(r).Replace('\\', '/'), Encoding.UTF8.GetBytes("pack" + i)));
            if (r.Next(2) == 0) entries.Add(("overrides/mods/mine0.jar", Encoding.UTF8.GetBytes("packs-version")));
            if (r.Next(2) == 0) entries.Add(("overrides/config/shared.toml", Encoding.UTF8.GetBytes("packs")));
            if (r.Next(3) == 0) entries.Add(("overrides/world/level.dat", Encoding.UTF8.GetBytes("packs-world")));
            if (r.Next(3) == 0) entries.Add(("server-overrides/saves/x/level.dat", Encoding.UTF8.GetBytes("packs-world2")));
            if (r.Next(3) == 0) entries.Add(("overrides/server.properties", Encoding.UTF8.GetBytes("server-port=1\nonline-mode=false")));

            var pack = Path.Combine(sandbox, "p.mrpack");
            using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
            {
                Add(zip, "modrinth.index.json", JsonSerializer.SerializeToUtf8Bytes(new
                {
                    formatVersion = 1,
                    game = "minecraft",
                    versionId = "1",
                    name = "Fuzz",
                    dependencies = new Dictionary<string, string> { ["minecraft"] = "1.20.1", ["fabric-loader"] = "0.15.0" },
                    files = Array.Empty<object>(),
                }));
                foreach (var (name, content) in entries)
                    try { Add(zip, name, content); } catch (ArgumentException) { /* a name the zip cannot hold */ }
            }

            var into = new PackIntoServer(new MrpackInstaller(modrinth: new NoModrinth()));
            PackIntoServer.Prepared? prepared = null;
            try
            {
                prepared = await into.PrepareAsync(server, ServerType.Fabric, pack, Mrpack.Read(pack), null);
            }
            catch (UserFacingException)
            {
                // A hostile pack refused whole: the server must be exactly as it was.
                refused++;
                AssertUntouched(server, mine, round);
                AssertCanaries(sandbox, outside, round);
                continue;
            }

            using (prepared)
            {
                // Nothing is written by preparing.
                AssertUntouched(server, mine, round, allowStaging: true);

                try
                {
                    into.Apply(prepared);
                }
                catch (UserFacingException)
                {
                    continue;
                }
            }

            applied++;
            AssertCanaries(sandbox, outside, round);
            AssertEverythingStaysInside(server, round);
            Assert.False(Directory.Exists(Path.Combine(server, ".modpack-staging")), $"round {round}: staging left");

            // The server's own world, eula, properties and operators are never replaced by the pack.
            foreach (var keep in new[] { "world/level.dat", "world/region/r.0.0.mca", "eula.txt", "server.properties", "ops.json" })
                if (mine.TryGetValue(keep, out var content))
                    Assert.Equal(content, File.ReadAllText(Path.Combine(server, keep)));

            // Every file of the server's is still there, or was kept aside whole.
            foreach (var (rel, content) in mine)
            {
                var now = Path.Combine(server, rel);
                if (File.Exists(now) && File.ReadAllText(now) == content) continue;

                var aside = Directory.Exists(Path.Combine(server, PackIntoServer.BackupFolder))
                    ? Directory.GetFiles(Path.Combine(server, PackIntoServer.BackupFolder), "*", SearchOption.AllDirectories)
                        .Any(f => f.Replace('\\', '/').EndsWith("/" + rel, StringComparison.OrdinalIgnoreCase) &&
                                  File.ReadAllText(f) == content)
                    : false;
                Assert.True(aside, $"round {round}: {rel} was lost");
            }
        }

        // The test has to have exercised both outcomes, or it proves little.
        Assert.True(applied >= 20, $"only {applied} packs were applied");
        Assert.True(refused >= 5, $"only {refused} packs were refused");
    }

    [Fact]
    public async Task A_pack_whose_download_fails_leaves_the_server_exactly_as_it_was()
    {
        var server = Directory.CreateDirectory(Path.Combine(_root, "srv")).FullName;
        Directory.CreateDirectory(Path.Combine(server, "mods"));
        File.WriteAllText(Path.Combine(server, "mods", "mine.jar"), "mine");

        var pack = Path.Combine(_root, "dl.mrpack");
        using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
        {
            var good = Encoding.UTF8.GetBytes("good");
            Add(zip, "modrinth.index.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                formatVersion = 1,
                game = "minecraft",
                versionId = "1",
                name = "Fuzz",
                dependencies = new Dictionary<string, string> { ["minecraft"] = "1.20.1", ["fabric-loader"] = "0.15.0" },
                files = new[]
                {
                    new
                    {
                        path = "mods/a.jar", hashes = new { sha512 = Convert.ToHexStringLower(SHA512.HashData(good)) },
                        downloads = new[] { "https://cdn.modrinth.com/a.jar" },
                    },
                    new
                    {
                        path = "mods/b.jar", hashes = new { sha512 = Convert.ToHexStringLower(SHA512.HashData(good)) },
                        downloads = new[] { "https://cdn.modrinth.com/b.jar" },
                    },
                },
            }));
            Add(zip, "overrides/config/x.toml", Encoding.UTF8.GetBytes("x"));
        }

        // The first file is served, the second is not found.
        var http = new HttpClient(new Serving(new Dictionary<string, byte[]> { ["https://cdn.modrinth.com/a.jar"] = Encoding.UTF8.GetBytes("good") }));
        var into = new PackIntoServer(new MrpackInstaller(http, new NoModrinth()));

        await Assert.ThrowsAnyAsync<Exception>(() =>
            into.PrepareAsync(server, ServerType.Fabric, pack, Mrpack.Read(pack), null));

        Assert.Equal(["mods"], Directory.GetFileSystemEntries(server).Select(Path.GetFileName));
        Assert.Equal(["mine.jar"], Directory.GetFiles(Path.Combine(server, "mods")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_download_with_the_wrong_hash_is_never_put_in_the_server()
    {
        var server = Directory.CreateDirectory(Path.Combine(_root, "srv2")).FullName;
        var pack = Path.Combine(_root, "hash.mrpack");
        using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
            Add(zip, "modrinth.index.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                formatVersion = 1,
                game = "minecraft",
                versionId = "1",
                name = "Fuzz",
                dependencies = new Dictionary<string, string> { ["minecraft"] = "1.20.1", ["fabric-loader"] = "0.15.0" },
                files = new[]
                {
                    new
                    {
                        path = "mods/a.jar", hashes = new { sha512 = Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes("promised"))) },
                        downloads = new[] { "https://cdn.modrinth.com/a.jar" },
                    },
                },
            }));
        var http = new HttpClient(new Serving(new Dictionary<string, byte[]> { ["https://cdn.modrinth.com/a.jar"] = Encoding.UTF8.GetBytes("swapped") }));
        var into = new PackIntoServer(new MrpackInstaller(http, new NoModrinth()));

        await Assert.ThrowsAsync<UserFacingException>(() =>
            into.PrepareAsync(server, ServerType.Fabric, pack, Mrpack.Read(pack), null));

        Assert.Empty(Directory.GetFileSystemEntries(server));
    }

    // ---------------------------------------------------------------- the Downloads folder

    [Fact]
    public void Whatever_is_in_Downloads_only_what_was_asked_for_ever_reaches_the_server()
    {
        for (var round = 0; round < 150; round++)
        {
            var r = new Random(5000 + round);
            var sandbox = Directory.CreateDirectory(Path.Combine(_root, "d" + round)).FullName;
            var server = Directory.CreateDirectory(Path.Combine(sandbox, "server")).FullName;
            var downloads = Directory.CreateDirectory(Path.Combine(sandbox, "dl")).FullName;

            var asked = Enumerable.Range(0, r.Next(1, 6)).Select(i => $"asked{i}.jar").ToList();
            var jar = ValidZip();
            var written = new Dictionary<string, byte[]>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            // Lookalikes, partial downloads, a folder named like a file, valid and invalid contents.
            foreach (var name in asked.Concat(["asked0.jar.crdownload", "asked1 (1).jar", "ASKED0.JAR", "other.jar",
                         "asked2.jar.part", "asked3.JAR", "readme.txt"]).Concat(Hostile.Where(h => !h.Contains('/') && !h.Contains('\\') && h.Length > 0)))
            {
                if (r.Next(3) == 0) continue;
                try
                {
                    var bytes = r.Next(4) == 0 ? Encoding.UTF8.GetBytes("not a zip") : jar;
                    File.WriteAllBytes(Path.Combine(downloads, name), bytes);
                    written[name] = bytes;
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
                {
                    // A name this system cannot hold.
                }
            }

            var assistant = new MissingFilesAssistant(server, asked.Select(n => new MissingFile("mods", n, null)).ToList(), downloads);
            assistant.Collect();
            assistant.Collect();
            assistant.Collect();

            var mods = Path.Combine(server, "mods");
            var landed = Directory.Exists(mods) ? Directory.GetFiles(mods).Select(Path.GetFileName).ToList() : [];
            foreach (var name in landed!)
            {
                Assert.Contains(name, asked);
                Assert.True(written.ContainsKey(name!), $"round {round}: {name} was never in Downloads");
                Assert.Equal(jar, File.ReadAllBytes(Path.Combine(mods, name!)));
            }

            Assert.Equal(new[] { "dl", "server" }, Directory.GetDirectories(sandbox).Select(Path.GetFileName).Order().ToArray());
            Assert.Empty(Directory.GetFiles(sandbox));
            Assert.DoesNotContain(Directory.GetFiles(server), f => Path.GetFileName(f) != PendingFiles.FileName);
        }
    }

    private static byte[] ValidZip()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Add(zip, "x.txt", Encoding.UTF8.GetBytes("x"));
        return buffer.ToArray();
    }

    // ---------------------------------------------------------------- helpers

    private static void AssertUntouched(string server, Dictionary<string, string> mine, int round, bool allowStaging = false)
    {
        var expected = mine.Keys.Select(k => k.Replace('/', Path.DirectorySeparatorChar)).Order().ToList();
        var actual = Directory.GetFiles(server, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(server, f))
            .Where(f => !allowStaging || !f.StartsWith(".modpack-staging"))
            .Order().ToList();
        Assert.True(expected.SequenceEqual(actual, StringComparer.OrdinalIgnoreCase), $"round {round}: server files changed");
        foreach (var (rel, content) in mine)
            Assert.Equal(content, File.ReadAllText(Path.Combine(server, rel)));
    }

    private static void AssertCanaries(string sandbox, string outside, int round)
    {
        Assert.Equal("canary", File.ReadAllText(Path.Combine(sandbox, "evil.jar")));
        Assert.Equal("canary", File.ReadAllText(Path.Combine(sandbox, "server-sibling.txt")));
        Assert.Equal(["canary.txt"], Directory.GetFiles(outside).Select(Path.GetFileName));
        Assert.True(Directory.GetFiles(sandbox).Length == 3 || Directory.GetFiles(sandbox).Length == 4,
            $"round {round}: stray files beside the server: {string.Join(", ", Directory.GetFiles(sandbox).Select(Path.GetFileName))}");
    }

    private static void AssertEverythingStaysInside(string server, int round)
    {
        var root = Path.GetFullPath(server) + Path.DirectorySeparatorChar;
        foreach (var f in Directory.GetFileSystemEntries(server, "*", SearchOption.AllDirectories))
            Assert.StartsWith(root, Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase);
        Assert.True(true, $"round {round}");
    }

    private static void Add(ZipArchive zip, string name, byte[] content)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(content);
    }

    private sealed class NoModrinth : ModrinthService
    {
        public override Task<Dictionary<string, Models.Modrinth.VersionResult>> GetVersionsByHashAsync(
            IEnumerable<string> sha1Hashes, CancellationToken ct = default) =>
            Task.FromResult(new Dictionary<string, Models.Modrinth.VersionResult>());
    }

    private sealed class Serving(Dictionary<string, byte[]> served) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(served.TryGetValue(request.RequestUri!.ToString(), out var bytes)
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes), RequestMessage = request }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { RequestMessage = request });
    }
}

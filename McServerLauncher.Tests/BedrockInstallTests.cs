using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Putting a Bedrock build in a folder, and making a server of it, with a tiny archive served from
/// memory: nothing here reaches Mojang.
/// </summary>
public sealed class BedrockInstallTests : IDisposable
{
    private static readonly BedrockRelease Release = new("1.26.71.1",
        "https://www.minecraft.net/bedrockdedicatedserver/bin-win/bedrock-server-1.26.71.1.zip", Preview: false);

    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-bds-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private sealed class Serves(byte[] archive, byte[]? md5) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(archive),
                RequestMessage = request,
            };
            response.Content.Headers.ContentMD5 = md5;
            return Task.FromResult(response);
        }
    }

    private static byte[] Archive(params (string Name, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        return memory.ToArray();
    }

    private static byte[] Build(string program) => Archive(
        (BedrockServer.ExecutableName, program),
        ("server.properties", "server-name=Dedicated Server\nserver-port=19132\nallow-list=true\nlevel-seed=\n"),
        ("allowlist.json", "[]"),
        ("permissions.json", "[]"),
        ("behavior_packs/vanilla/manifest.json", program));

    private static BedrockInstall Installer(byte[] archive, bool genuine = true, byte[]? md5 = null) =>
        new(new HttpClient(new Serves(archive, md5 ?? MD5.HashData(archive))), _ => genuine);

    private string Text(string name) => File.ReadAllText(Path.Combine(_folder, name));

    [Fact]
    public async Task ABuildLandsInTheFolderAndLeavesNothingOfItsOwnBehind()
    {
        await Installer(Build("v1")).InstallAsync(Release, _folder, log: null);

        Assert.True(BedrockServer.IsServerFolder(_folder));
        Assert.Equal("v1", Text(BedrockServer.ExecutableName));
        Assert.Equal("v1", Text("behavior_packs/vanilla/manifest.json"));
        Assert.DoesNotContain(Directory.EnumerateDirectories(_folder), d => Path.GetFileName(d).StartsWith('.'));
    }

    [Fact]
    public async Task ANewerBuildReplacesTheProgramAndKeepsWhatIsTheOwners()
    {
        await Installer(Build("v1")).InstallAsync(Release, _folder, log: null);
        File.WriteAllText(Path.Combine(_folder, "server.properties"), "server-name=Mine\n");
        File.WriteAllText(Path.Combine(_folder, "allowlist.json"), """[{"name":"Ana"}]""");
        Directory.CreateDirectory(Path.Combine(_folder, "worlds", "W"));
        File.WriteAllText(Path.Combine(_folder, "worlds", "W", "level.dat"), "world");

        await Installer(Build("v2")).InstallAsync(Release, _folder, log: null);

        Assert.Equal("v2", Text(BedrockServer.ExecutableName));
        Assert.Equal("v2", Text("behavior_packs/vanilla/manifest.json"));
        Assert.Equal("server-name=Mine\n", Text("server.properties"));
        Assert.Equal(["Ana"], BedrockGuestList.Read(_folder));
        Assert.Equal("world", Text("worlds/W/level.dat"));
    }

    [Fact]
    public async Task ABadDownloadChangesNothing()
    {
        await Installer(Build("v1")).InstallAsync(Release, _folder, log: null);

        // Not signed by Microsoft, damaged on the way, without the program, and escaping the folder.
        await Assert.ThrowsAsync<UserFacingException>(() =>
            Installer(Build("v2"), genuine: false).InstallAsync(Release, _folder, null));
        await Assert.ThrowsAnyAsync<Exception>(() =>
            Installer(Build("v2"), md5: new byte[16]).InstallAsync(Release, _folder, null));
        await Assert.ThrowsAsync<UserFacingException>(() =>
            Installer(Archive(("readme.txt", "hi"))).InstallAsync(Release, _folder, null));
        await Assert.ThrowsAsync<UserFacingException>(() =>
            Installer(Archive(("../../out.txt", "hi"))).InstallAsync(Release, _folder, null));

        Assert.Equal("v1", Text(BedrockServer.ExecutableName));
        Assert.False(File.Exists(Path.Combine(_folder, "..", "out.txt")));
        Assert.DoesNotContain(Directory.EnumerateDirectories(_folder), d => Path.GetFileName(d).StartsWith('.'));
    }

    [Fact]
    public async Task ABuildFromAnotherHostIsNotFetched() =>
        await Assert.ThrowsAnyAsync<Exception>(() => Installer(Build("v1")).InstallAsync(
            Release with { Url = "https://example.com/bedrock-server-1.26.71.1.zip" }, _folder, null));

    // --- making a server of it ---

    private sealed class OneRelease : BedrockReleases
    {
        public override Task<BedrockRelease> GetLatestAsync(bool preview, CancellationToken ct = default) =>
            Task.FromResult(Release with { Preview = preview });
    }

    private NewServerPlan Plan(IReadOnlyList<string>? guests, bool eula = true) => new(
        Name: "Casa; de Ana", Folder: _folder, Type: ServerType.Bedrock,
        Version: new MinecraftVersion { Id = "", Type = "release" }, Memory: MemoryMode.Automatic, MinRamGb: 2,
        MaxRamGb: 4, Port: 19140, Seed: "123", MultiVersion: false, Hydraulic: false, Playit: false,
        Crossplay: false, AcceptEula: eula, Guests: guests);

    private static ServerProvisioningService Service(byte[] build) => new(installer:
        new ServerJarInstaller(bedrockReleases: new OneRelease(), bedrock: Installer(build)));

    [Fact]
    public async Task ANewServerHasItsNamePortSeedAndGuestsBeforeItsFirstStart()
    {
        var config = await Service(Build("v1")).CreateAsync(Plan(["Ana", "Luis"]), _ => { });

        var properties = new ServerPropertiesService().Read(Path.Combine(_folder, "server.properties"));
        Assert.Equal("Casa  de Ana", properties["server-name"]);
        Assert.Equal("19140", properties["server-port"]);
        Assert.Equal("123", properties["level-seed"]);
        Assert.Equal("true", properties["allow-list"]);
        Assert.Equal(["Ana", "Luis"], BedrockGuestList.Read(_folder));

        Assert.Equal(ServerType.Bedrock, config.Type);
        Assert.Equal("1.26.71.1", config.GameVersion);
        Assert.Equal(BedrockServer.ExecutableName, config.JarFile);
        Assert.False(config.CrossplayEnabled);
        Assert.False(File.Exists(Path.Combine(_folder, "eula.txt")));   // Java's; nothing reads it here
        Assert.False(File.Exists(Path.Combine(_folder, "run.bat")));
    }

    [Fact]
    public async Task AServerForAnyoneHasNoGuestList()
    {
        await Service(Build("v1")).CreateAsync(Plan(guests: null), _ => { });

        Assert.Equal("false", new ServerPropertiesService()
            .Read(Path.Combine(_folder, "server.properties"))["allow-list"]);
    }

    [Fact]
    public async Task NothingIsDownloadedUntilTheTermsAreAccepted()
    {
        await Assert.ThrowsAsync<UserFacingException>(() =>
            Service(Build("v1")).CreateAsync(Plan(["Ana"], eula: false), _ => { }));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }
}

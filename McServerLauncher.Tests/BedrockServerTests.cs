using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// What the app reads from a Bedrock server and what it writes for it. The console lines, the answer
/// to <c>save query</c> and the list of downloads are what version 1.26.71.1 and Mojang's service gave.
/// </summary>
public sealed class BedrockServerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-bedrock-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private string GuestFile => Path.Combine(_folder, "allowlist.json");

    // --- the console ---

    [Theory]
    [InlineData("[2026-12-24 16:35:46:417 INFO] Server started.", "[16:35:46 INFO]: Server started.")]
    [InlineData("[2026-12-24 16:35:46:417 WARN]", "[16:35:46 WARN]: ")]
    [InlineData("NO LOG FILE! - setting up server logging...", "NO LOG FILE! - setting up server logging...")]
    [InlineData("Steve joined the game", "  Steve joined the game")]
    public void ALineIsRewrittenIntoTheShapeTheAppReads(string line, string expected) =>
        Assert.Equal(expected, BedrockConsole.Normalize(line));

    [Theory]
    [InlineData("[13:58:54 INFO]: Version: 1.26.71.1", "1.26.71.1", false)]
    [InlineData("[13:59:09 INFO]: Version: 1.27.0-beta22", "1.27.0.22", true)]   // the list calls it 1.27.0.22
    public void TheVersionIsReadAsMojangsListWritesIt(string line, string version, bool preview) =>
        Assert.Equal((version, preview), BedrockConsole.ParseVersion(line));

    [Theory]
    [InlineData("Version: 1.26.71.1")]
    [InlineData("[13:58:54 INFO]: Version: soon")]
    [InlineData("[13:58:54 INFO]: Player Version: 1.26.71.1")]
    public void AnythingElseSaysNoVersion(string line) => Assert.Null(BedrockConsole.ParseVersion(line));

    [Theory]
    [InlineData("""{"name":"Mine","protocol":2259,"version":"1.26.71","level":"Bedrock level","players":0,"maxPlayers":10,"gameType":0}""", 2259)]
    [InlineData("""{"protocol":"2259"}""", null)]
    [InlineData("""{"protocol":-1}""", null)]
    [InlineData("[]", null)]
    [InlineData("not json", null)]
    public void TheProtocolIsReadFromTheServersOwnAnswer(string answer, int? protocol) =>
        Assert.Equal(protocol, BedrockStatus.ParseProtocol(answer));

    [Fact]
    public async Task NobodyAnsweringIsNoProtocol() =>
        Assert.Null(await BedrockStatus.ProtocolAsync(TestPorts.Next()));

    [Fact]
    public void OnlyTheServersOwnMessageMeansItIsReady()
    {
        Assert.True(BedrockConsole.IsReady(BedrockConsole.Normalize("[2026-12-24 16:35:46:417 INFO] Server started.")));
        Assert.False(BedrockConsole.IsReady("Server started."));
        Assert.False(BedrockConsole.IsReady(BedrockConsole.Normalize("[2026-12-24 16:35:43:819 INFO] Starting Server")));
    }

    [Fact]
    public void TheListOfFilesIsReadOnlyRightAfterTheServerSaysItIsReady()
    {
        const string list = "Mundo ñ, prueba/db/000003.log:575, Mundo ñ, prueba/db/CURRENT:16, Mundo ñ, prueba/level.dat:3059";
        var reader = new BedrockSaveReader();

        Assert.Null(reader.Read(list));
        Assert.Null(reader.Read(BedrockConsole.Normalize(
            "[2026-12-24 16:35:57:064 INFO] Data saved. Files are now ready to be copied.")));
        var files = reader.Read(list);

        Assert.Equal(
            [new("Mundo ñ, prueba/db/000003.log", 575), new("Mundo ñ, prueba/db/CURRENT", 16),
             new BedrockSavedFile("Mundo ñ, prueba/level.dat", 3059)], files);
        Assert.Null(reader.Read(list));
    }

    [Fact]
    public void AListUnderstoodInPartIsNoList() =>
        Assert.Null(BedrockConsole.ParseSavedFiles("World/level.dat:3059, something else"));

    // --- which build ---

    private const string Links = """
        {"result":{"links":[
          {"downloadType":"serverBedrockWindows","downloadUrl":"https://www.minecraft.net/bedrockdedicatedserver/bin-win/bedrock-server-1.26.71.1.zip"},
          {"downloadType":"serverBedrockLinux","downloadUrl":"https://www.minecraft.net/bedrockdedicatedserver/bin-linux/bedrock-server-1.26.71.1.zip"},
          {"downloadType":"serverBedrockPreviewWindows","downloadUrl":"https://www.minecraft.net/bedrockdedicatedserver/bin-win-preview/bedrock-server-1.26.80.22.zip"},
          {"downloadType":"serverJar","downloadUrl":"https://example.com/server.jar"}]}}
        """;

    [Theory]
    [InlineData("serverBedrockWindows", "1.26.71.1")]
    [InlineData("serverBedrockPreviewWindows", "1.26.80.22")]
    public void TheBuildOfAChannelComesWithItsVersion(string downloadType, string version) =>
        Assert.Equal(version, BedrockReleases.Parse(Links, downloadType, preview: false)?.Version);

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"result":{"links":null}}""")]
    [InlineData("""{"result":{"links":[1,{"downloadType":"serverBedrockWindows"}]}}""")]
    public void AListLaidOutInAnotherWayHasNoBuild(string json) =>
        Assert.Null(BedrockReleases.Parse(json, "serverBedrockWindows", preview: false));

    [Fact]
    public void ThereIsABuildForWindowsAndLinuxOnIntelAndNowhereElse()
    {
        Assert.Equal("serverBedrockWindows", BedrockReleases.DownloadTypeFor(false, OSPlatform.Windows, Architecture.X64));
        Assert.Equal("serverBedrockPreviewLinux", BedrockReleases.DownloadTypeFor(true, OSPlatform.Linux, Architecture.X64));
        Assert.Null(BedrockReleases.DownloadTypeFor(false, OSPlatform.Windows, Architecture.Arm64));
        Assert.Null(BedrockReleases.DownloadTypeFor(false, null, Architecture.X64));
    }

    // --- the guest list ---

    [Theory]
    [InlineData("  Ana Gamer 12 ", "Ana Gamer 12")]
    [InlineData("José#1234", "José#1234")]
    [InlineData("", null)]
    [InlineData("a\" b", null)]
    [InlineData("two\nlines", null)]
    [InlineData("back\\slash", null)]
    [InlineData("a name far longer than any Xbox name can be", null)]
    public void ANameThatWouldBreakTheCommandIsRefused(string typed, string? expected) =>
        Assert.Equal(expected, BedrockGuestList.CleanName(typed));

    [Fact]
    public void AddingSomebodyKeepsWhatTheServerWroteAboutTheOthers()
    {
        File.WriteAllText(GuestFile, """[{"ignoresPlayerLimit":true,"name":"Ana","xuid":"2535"}]""");

        BedrockGuestList.Add(_folder, "Luis");
        BedrockGuestList.Add(_folder, "ana");   // already there: names are not case-sensitive

        Assert.Equal(["Ana", "Luis"], BedrockGuestList.Read(_folder));
        Assert.Contains("2535", File.ReadAllText(GuestFile));

        BedrockGuestList.Remove(_folder, "ANA");
        Assert.Equal(["Luis"], BedrockGuestList.Read(_folder));
    }

    [Theory]
    [InlineData("null")]   // what the server leaves after its last guest is removed
    [InlineData("")]
    [InlineData("[]")]
    public void AnEmptyListOfAnyKindTakesTheFirstGuest(string text)
    {
        File.WriteAllText(GuestFile, text);

        Assert.Empty(BedrockGuestList.Read(_folder));
        BedrockGuestList.Add(_folder, "Ana");
        Assert.Equal(["Ana"], BedrockGuestList.Read(_folder));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"name":"Ana"}""")]
    public void ADamagedListIsLeftAlone(string text)
    {
        File.WriteAllText(GuestFile, text);

        Assert.Empty(BedrockGuestList.Read(_folder));
        Assert.Throws<UserFacingException>(() => BedrockGuestList.Add(_folder, "Ana"));
        Assert.False(BedrockGuestList.WriteInitial(_folder, ["Ana"]));
        Assert.Equal(text, File.ReadAllText(GuestFile));
    }

    // --- the world ---

    /// <summary>A Bedrock <c>level.dat</c>: a header, then low-byte-first tags with the seed among others.</summary>
    internal static byte[] LevelDat(long seed)
    {
        var body = new List<byte> { 10, 0, 0 };
        void Name(byte type, string name)
        {
            body.Add(type);
            body.AddRange([(byte)name.Length, 0]);
            body.AddRange(Encoding.UTF8.GetBytes(name));
        }

        Name(8, "LevelName"); body.AddRange([2, 0, (byte)'h', (byte)'i']);
        Name(9, "lastOpenedWithVersion"); body.Add(3); body.AddRange([1, 0, 0, 0, 7, 0, 0, 0]);
        Name(10, "abilities"); Name(1, "mayfly"); body.Add(1); body.Add(0);
        Name(4, "RandomSeed");
        var number = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(number, seed);
        body.AddRange(number);
        body.Add(0);

        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header, 10);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), body.Count);
        return [.. header, .. body];
    }

    private string MakeWorld(string name, long seed)
    {
        File.WriteAllText(Path.Combine(_folder, BedrockServer.ExecutableName), "program");
        File.WriteAllText(Path.Combine(_folder, "server.properties"), $"level-name={name}\n");
        var world = Directory.CreateDirectory(Path.Combine(_folder, "worlds", name)).FullName;
        File.WriteAllBytes(Path.Combine(world, "level.dat"), LevelDat(seed));
        return world;
    }

    [Theory]
    [InlineData(1234567890123L)]
    [InlineData(-42L)]
    public void TheSeedIsReadFromTheWorldInsideWorlds(long seed)
    {
        var world = MakeWorld("Mi mundo", seed);

        Assert.Equal(seed, BedrockLevel.ReadSeed(Path.Combine(world, "level.dat")));
        Assert.True(ServerCreationService.WorldExists(_folder));
        // The name carries the folder every Bedrock world is in, so that it leads to the world.
        var name = new WorldBackupService().GetLevelName(
            new ServerConfig { FolderPath = _folder, Type = ServerType.Bedrock });
        Assert.Equal("worlds/Mi mundo", name);
        Assert.Equal(world, WorldLayout.WorldFolderFor(_folder, name));
    }

    [Fact]
    public void AWorldFileCutShortHasNoSeedAndThrowsNothing()
    {
        var file = Path.Combine(_folder, "level.dat");
        var whole = LevelDat(99);
        for (var length = 0; length < whole.Length; length++)
        {
            File.WriteAllBytes(file, whole[..length]);
            Assert.Null(BedrockLevel.ReadSeed(file));
        }
    }

    // --- settings it takes while it runs ---

    [Fact]
    public void OnlySettingsWithACommandAreSentToARunningServer()
    {
        var commands = BedrockServer.CommandsFor(new Dictionary<string, string>
        {
            ["difficulty"] = "hard",
            ["allow-list"] = "false",
            ["allow-cheats"] = "true",
            ["max-players"] = "20",
        });

        Assert.Equal(["difficulty hard", "changesetting allow-cheats true", "allowlist off"], commands);
        Assert.Empty(BedrockServer.CommandsFor(new Dictionary<string, string> { ["max-players"] = "20" }));
    }

    [Fact]
    public void ASemicolonNeverReachesTheName() =>
        Assert.Equal("Casa  de Ana", BedrockServer.SafeName("Casa; de Ana"));
}

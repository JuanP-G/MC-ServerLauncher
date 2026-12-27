using System.IO.Compression;
using System.Text;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>A Bedrock server's worlds, its world's rules, and asking it how many are on.</summary>
public sealed class BedrockWorldsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-bds-worlds-").FullName;
    private readonly ServerConfig _config;

    public BedrockWorldsTests()
    {
        File.WriteAllText(Path.Combine(_folder, BedrockServer.ExecutableName), "program");
        File.WriteAllText(Path.Combine(_folder, "server.properties"), "level-name=Casa\nlevel-seed=old\n");
        _config = new ServerConfig { FolderPath = _folder, Type = ServerType.Bedrock, LastKnownSeed = 7 };
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private string World(string folder, string name, string content = "level")
    {
        var path = Path.Combine(_folder, "worlds", folder);
        Directory.CreateDirectory(Path.Combine(path, "db"));
        File.WriteAllText(Path.Combine(path, "level.dat"), content);
        File.WriteAllText(Path.Combine(path, "levelname.txt"), name);
        File.WriteAllText(Path.Combine(path, "db", "CURRENT"), "db of " + name);
        return path;
    }

    private string Archive(string name, params (string Entry, string Text)[] files)
    {
        var path = Path.Combine(_folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in files)
        {
            using var stream = zip.CreateEntry(entry).Open();
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
        return path;
    }

    private Dictionary<string, string> Properties() =>
        new ServerPropertiesService().Read(_config.PropertiesPath);

    [Fact]
    public void TheOneBeingPlayedComesFirstEvenBeforeItIsMade()
    {
        World("Zeta", "El de Zeta");
        var before = BedrockWorlds.List(_folder);
        Assert.Equal(["Casa", "Zeta"], before.Select(w => w.Folder));
        Assert.False(before[0].Exists);

        World("Casa", "Mi casa");
        var after = BedrockWorlds.List(_folder);
        Assert.Equal(["Mi casa", "El de Zeta"], after.Select(w => w.Name));
        Assert.All(after, w => Assert.True(w.Exists && w.Bytes > 0));
    }

    [Fact]
    public void ChoosingAWorldForgetsTheSeedOfTheOther()
    {
        BedrockWorlds.Choose(_config, "Zeta");
        Assert.Equal("Zeta", Properties()["level-name"]);
        Assert.Equal(string.Empty, Properties()["level-seed"]);   // or the next new world would be the last one again
        Assert.Null(_config.LastKnownSeed);

        BedrockWorlds.Choose(_config, "Nuevo", " 123 ");
        Assert.Equal("123", Properties()["level-seed"]);
    }

    [Theory]
    [InlineData("Isla de los amigos", "Isla de los amigos")]
    [InlineData("a/b\\c:d", "a b c d")]
    [InlineData("  ..  ", null)]
    [InlineData("..", null)]
    [InlineData("nombre;otro", "nombre otro")]
    [InlineData("CON", "_CON")]
    [InlineData("fin. ", "fin")]
    [InlineData(null, null)]
    public void AWorldNameIsOneAFolderCanHave(string? typed, string? expected) =>
        Assert.Equal(expected, BedrockWorlds.CleanName(typed));

    [Fact]
    public void AWorldComesInBesideTheOthersAndGoesOutTheSame()
    {
        World("Casa", "Casa", "mine");
        var file = Archive("export.mcworld", ("level.dat", "theirs"), ("levelname.txt", "Casa"), ("db/CURRENT", "x"));

        var added = BedrockWorlds.Import(_folder, file);

        Assert.Equal("Casa (2)", added);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(_folder, "worlds", "Casa", "level.dat")));
        Assert.Equal("Casa", Properties()["level-name"]);   // brought, not chosen
        Assert.False(Directory.Exists(Path.Combine(_folder, ".bedrock-import")));

        var copy = Path.Combine(_folder, "out.mcworld");
        BedrockWorlds.Export(_folder, added, copy);
        using var zip = ZipFile.OpenRead(copy);
        Assert.Equal(["db/CURRENT", "level.dat", "levelname.txt"], zip.Entries.Select(e => e.FullName).Order());
    }

    [Fact]
    public void AWorldInAFolderOfItsOwnIsFoundAndAnythingElseIsRefused()
    {
        Assert.Equal("dentro", BedrockWorlds.Import(_folder, Archive("dentro.zip", ("w/level.dat", "x"))));

        Assert.Throws<UserFacingException>(() => BedrockWorlds.Import(_folder, Archive("no.zip", ("readme.txt", "x"))));
        Assert.Throws<UserFacingException>(() =>
            BedrockWorlds.Import(_folder, Archive("out.zip", ("level.dat", "x"), ("../../escapes.txt", "x"))));
        var notZip = Path.Combine(_folder, "text.mcworld");
        File.WriteAllText(notZip, "not a zip");
        Assert.Throws<UserFacingException>(() => BedrockWorlds.Import(_folder, notZip));

        Assert.Equal(["dentro"], Directory.GetDirectories(Path.Combine(_folder, "worlds")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task ABackupOfOneWorldIsNeverRestoredOverAnother()
    {
        World("Casa", "Casa", "first");
        var other = World("Zeta", "Zeta", "second");
        var backups = new WorldBackupService();
        var zip = await backups.CreateBackupAsync(_config, "manual");
        Assert.Equal("Casa", WorldBackupService.WorldOf(Path.GetFileName(zip!)));

        BedrockWorlds.Choose(_config, "Zeta");
        await Assert.ThrowsAsync<UserFacingException>(() => backups.RestoreBackupAsync(_config, zip!));
        Assert.Equal("second", File.ReadAllText(Path.Combine(other, "level.dat")));

        BedrockWorlds.Choose(_config, "Casa");
        await backups.RestoreBackupAsync(_config, zip!);
        Assert.Equal("first", File.ReadAllText(Path.Combine(_folder, "worlds", "Casa", "level.dat")));
    }

    [Fact]
    public async Task PlayingOneWorldDoesNotUseUpTheBackupsOfAnother()
    {
        World("Casa", "Casa");
        World("Zeta", "Zeta");
        _config.BackupRetention = 1;
        var now = new DateTime(2026, 12, 24, 10, 0, 0);
        var backups = new WorldBackupService { Now = () => now = now.AddSeconds(1) };
        await backups.CreateBackupAsync(_config, "start");
        BedrockWorlds.Choose(_config, "Zeta");
        for (var i = 0; i < 3; i++) await backups.CreateBackupAsync(_config, "start");

        Assert.Equal(["Casa", "Zeta"],
            backups.ListBackups(_config).Select(b => WorldBackupService.WorldOf(b.FileName)!).Order());
    }

    // ---------------------------------------------------------------- rules

    /// <summary>What version 1.26.71.1 answered, as the app reads it.</summary>
    private const string RulesLine = "[16:36:02 INFO]: commandBlockOutput = true, keepInventory = false, " +
        "pvp = true, playerWaypoints = everyone, randomTickSpeed = 1, invisibleArmor = false";

    [Fact]
    public void TheAnswerWithEveryRuleIsToldFromTheOneAboutOne()
    {
        var rules = BedrockRules.Parse(RulesLine)!;
        Assert.Equal("true", rules["pvp"]);
        Assert.Equal("everyone", rules["playerWaypoints"]);
        Assert.Null(BedrockRules.Parse("[16:37:21 INFO]: pvp = false"));
        Assert.Null(BedrockRules.Parse("[16:37:21 INFO]: Game rule pvp has been updated to false"));
        Assert.Null(BedrockRules.Parse("pvp = true, keepInventory = false"));
    }

    [Fact]
    public void WhatIsKeptIsPerWorldAndAnythingOddInTheFileIsLeftOut()
    {
        var casa = new BedrockWorldRules();
        casa.Pending["pvp"] = "false";
        casa.Known["randomTickSpeed"] = "3";
        BedrockRules.Write(_folder, "Casa", casa);
        BedrockRules.Write(_folder, "Zeta", new BedrockWorldRules());

        var pvp = BedrockRules.All.Single(r => r.Name == "pvp");
        Assert.Equal("false", BedrockRules.Read(_folder, "Casa").ValueOf(pvp));
        Assert.Equal("true", BedrockRules.Read(_folder, "Zeta").ValueOf(pvp));

        // The values are typed into a console: one that is not a value of the rule never gets there.
        File.WriteAllText(Path.Combine(_folder, BedrockRules.FileName),
            """{"Casa":{"Known":null,"Pending":{"pvp":"true\nstop","randomTickSpeed":"99999","keepInventory":"true","op":"x"}}}""");
        Assert.Equal(["keepInventory"], BedrockRules.Read(_folder, "Casa").Pending.Keys);

        File.WriteAllText(Path.Combine(_folder, BedrockRules.FileName), "{ broken");
        Assert.Empty(BedrockRules.Read(_folder, "Casa").Pending);
    }

    // ---------------------------------------------------------------- how many are on

    private const string NobodyOn = "[16:35:51 INFO]: There are 0/10 players online:";
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task TheAnswerToTheAppIsKeptOutOfTheConsoleAndTheOwnersIsNot()
    {
        var count = new BedrockPlayerCount();
        Assert.False(count.Swallow(NobodyOn));   // the owner typed "list"

        var answer = count.Asked(Now);
        Assert.False(count.Swallow("[16:35:51 INFO]: Player said: There are 0/10 players online: jaja"));
        Assert.True(count.Swallow("[16:35:51 INFO]: There are 2/10 players online:"));
        Assert.True(count.Swallow("Ana Gamer 12, LuisCraft"));
        Assert.False(count.Swallow("Ana Gamer 12, LuisCraft"));
        Assert.Equal(2, await answer);
        Assert.Equal(2, count.Online);
    }

    [Fact]
    public void ALineOfTheServersRightAfterTheAnswerIsNotTakenForTheNames()
    {
        var count = new BedrockPlayerCount();
        _ = count.Asked(Now);
        count.Swallow(NobodyOn);
        Assert.False(count.Swallow("[16:35:52 WARN]: something else"));
    }

    [Fact]
    public async Task NoAnswerIsNotNobody()
    {
        var count = new BedrockPlayerCount();
        _ = count.Asked(Now);
        count.Swallow(NobodyOn);
        Assert.Equal(0, count.Online);
        Assert.False(count.IsDue(Now.AddSeconds(5)));
        Assert.True(count.IsDue(Now + BedrockPlayerCount.Every));

        var unanswered = count.Asked(Now.AddMinutes(1));
        count.GiveUpIfLate(Now.AddMinutes(1) + BedrockPlayerCount.Patience);
        Assert.Null(await unanswered);
        Assert.Null(count.Online);
    }
}

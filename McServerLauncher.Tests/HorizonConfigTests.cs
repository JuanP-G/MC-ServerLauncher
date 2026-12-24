using System.IO;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Tests;

/// <summary>How the settings pages read a Horizon server's <c>server.toml</c> and what they ask Horizon to save.</summary>
public sealed class HorizonConfigTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("hz-config").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Toml => HorizonConfig.PathIn(_folder);

    // As Horizon writes it after `config set server.motd="§6Linea uno\n§bLinea dos"`.
    private const string WrittenByHorizon =
        """""
        [server]
        motd = """
        §6Linea uno
        §b[VIP] tag = "x""""  # the line under the server's name in the server list
        port = 25599                 # the port players connect to
        bind = ""                    # listen on every address
        max_players = 7
        whitelist = false
        view_distance = 12

        [world]
        name = "mundo"
        game_mode = "creative"
        difficulty = "hard"

        [properties]
        pvp = false
        "rcon.port" = 25575
        max-players = 99

        [engine]
        resources = ""
        parallel_tick = true
        low_memory = false
        """"";

    [Fact]
    public void AMotdOnTwoLinesIsReadWholeAndWhatFollowsItKeepsItsTable()
    {
        File.WriteAllText(Toml, WrittenByHorizon);

        var toml = PumpkinConfig.Read(Toml);

        Assert.Equal("§6Linea uno\n§b[VIP] tag = \"x\"", toml["server.motd"]);
        Assert.Equal("25599", toml["server.port"]);
        Assert.False(toml.ContainsKey("VIP] tag"));
        Assert.Equal("mundo", toml["world.name"]);
    }

    [Fact]
    public void AMultiLineStringThatNeverClosesIsNotAValue()
    {
        File.WriteAllText(Toml, "[server]\nmotd = \"\"\"\nnever closed\n");

        Assert.False(PumpkinConfig.Read(Toml).ContainsKey("server.motd"));
    }

    [Fact]
    public void ThePagesSeeServerTomlOverTheServerPropertiesHorizonLastWrote()
    {
        File.WriteAllText(Toml, WrittenByHorizon);
        File.WriteAllText(Path.Combine(_folder, "server.properties"),
            "pvp=true\nallow-flight=true\nmax-players=20\nview-distance=10\n");

        var read = HorizonConfig.ReadAsProperties(_folder);

        // Named in server.toml: those win, over both other layers.
        Assert.Equal("7", read["max-players"]);
        Assert.Equal("12", read["view-distance"]);
        Assert.Equal("creative", read["gamemode"]);
        Assert.Equal("hard", read["difficulty"]);
        Assert.Equal("false", read["white-list"]);
        Assert.Equal(string.Empty, read["server-ip"]);
        // The [properties] table over the file, and the file for what neither names.
        Assert.Equal("false", read["pvp"]);
        Assert.Equal("25575", read["rcon.port"]);
        Assert.Equal("true", read["allow-flight"]);
        // The engine switches, under a name no server.properties key can have.
        Assert.Equal("true", read[HorizonConfig.TomlPrefix + "engine.parallel_tick"]);
        Assert.Equal("false", read[HorizonConfig.TomlPrefix + "engine.low_memory"]);
        // The MOTD in server.properties form, which gives back what the file holds.
        Assert.Equal("§6Linea uno\n§b[VIP] tag = \"x\"", MotdDocument.FromProperties(read["motd"]).ToCodes());
    }

    [Fact]
    public void ANewServerShowsHorizonsDefaults()
    {
        File.WriteAllText(Toml, "[server]\nmotd = \"\"\nport = 25565\n[engine]\nresources = \"\"\n");

        var read = HorizonConfig.ReadAsProperties(_folder);

        Assert.Equal(ServerPropertiesService.DefaultMotd, read["motd"]);
        Assert.Equal("20", read["max-players"]);
        Assert.Equal("world", read["level-name"]);
    }

    [Fact]
    public void EachChangeGoesToItsOwnKey()
    {
        var args = HorizonConfig.SetArguments(new Dictionary<string, string>
        {
            ["max-players"] = "8",
            ["gamemode"] = "creative",
            ["pvp"] = "false",
            ["spawn-protection"] = "4\r\nenable-rcon=true",
            [HorizonConfig.TomlPrefix + "engine.parallel_tick"] = "true",
        });

        Assert.Equal(
        [
            "server.max_players=8",
            "world.game_mode=creative",
            "properties.pvp=false",
            "properties.spawn-protection=4enable-rcon=true",
            "engine.parallel_tick=true",
        ], args);
    }

    [Fact]
    public void TheMotdIsSavedWithItsRealCodesAndLineBreak()
    {
        var page = MotdDocument.ToPropertiesText("§6Linea uno\n§bLinea dos");

        var args = HorizonConfig.SetArguments(new Dictionary<string, string> { ["motd"] = page });

        Assert.Equal(["server.motd=§6Linea uno\n§bLinea dos"], args);
    }

    [Fact]
    public void EveryNamedKeyIsReadBackFromWhereItIsSaved()
    {
        // One table both ways: a key saved under one name and read under another would look unsaved.
        Assert.Equal(HorizonConfig.TomlKeys.Count, HorizonConfig.TomlKeys.Values.Distinct().Count());

        foreach (var (property, tomlKey) in HorizonConfig.TomlKeys)
        {
            if (property == "motd") continue;
            var saved = Assert.Single(HorizonConfig.SetArguments(
                new Dictionary<string, string> { [property] = "42" }));
            Assert.Equal(tomlKey + "=42", saved);

            var dot = tomlKey.IndexOf('.');
            File.WriteAllText(Toml, $"[{tomlKey[..dot]}]\n{tomlKey[(dot + 1)..]} = 42\n[engine]\nresources = \"\"\n");
            Assert.Equal("42", HorizonConfig.ReadAsProperties(_folder)[property]);
        }
    }

    [Fact]
    public void TheProtectionSettingsNeverReachConfigSet()
    {
        var args = HorizonConfig.SetArguments(new Dictionary<string, string>
        {
            [HorizonConfig.TomlPrefix + "anticheat.enabled"] = "false",
            [HorizonConfig.TomlPrefix + "anticheat.combat.kick"] = "0",
            ["difficulty"] = "easy",
        });

        Assert.Equal(["world.difficulty=easy"], args);
    }

    [Theory]
    // As Horizon writes it, only commented out: the table is added at the end.
    [InlineData("# [anticheat]\n# enabled = true\n", "# [anticheat]\n# enabled = true\n\n[anticheat]\nenabled = false\n")]
    [InlineData("[anticheat]\r\nenabled = true # mine\r\n[server]\r\n", "[anticheat]\r\nenabled = false # mine\r\n[server]\r\n")]
    // A table without the line, and another table's "enabled" left alone.
    [InlineData("[anticheat]\nalerts = true\n[discord]\nenabled = true\n", "[anticheat]\nenabled = false\nalerts = true\n[discord]\nenabled = true\n")]
    [InlineData("[anticheat.timer]\nenabled = true\n", "[anticheat.timer]\nenabled = true\n\n[anticheat]\nenabled = false\n")]
    public void ASwitchChangesItsOwnLineAndNothingElse(string before, string after) =>
        Assert.Equal(after, HorizonConfig.SetKey(before, "anticheat", "enabled", "false"));

    [Theory]
    // A check's own table, its comment kept.
    [InlineData("[anticheat.combat]\nkick = 20 # mine\n", "0", "[anticheat.combat]\nkick = 0 # mine\n")]
    // No table yet.
    [InlineData("[anticheat]\n", "0", "[anticheat]\n\n[anticheat.combat]\nkick = 0\n")]
    // An empty value takes the line out, and adds nothing when there was none.
    [InlineData("[anticheat.combat]\nkick = 40\nalert = 5\n", "", "[anticheat.combat]\nalert = 5\n")]
    [InlineData("[anticheat]\n", "", "[anticheat]\n")]
    public void ANumberChangesItsOwnLineAndNothingElse(string before, string value, string after) =>
        Assert.Equal(after, HorizonConfig.SetKey(before, "anticheat.combat", "kick", value));

    [Fact]
    public void OnlySwitchesAndWholeNumbersAreWritten() =>
        Assert.Throws<ArgumentException>(() =>
            HorizonConfig.SetKey(string.Empty, "chat_filter", "mute_after", "1\n[server]"));

    [Fact]
    public void ASwitchInTheFileIsWhatThePageShows()
    {
        File.WriteAllText(Toml, HorizonConfig.SetKey("[engine]\nresources = \"x\"\n", "chat_filter", "enabled", "false"));

        var read = HorizonConfig.ReadAsProperties(_folder);

        Assert.Equal("false", read[HorizonConfig.TomlPrefix + "chat_filter.enabled"]);
        Assert.False(read.ContainsKey(HorizonConfig.TomlPrefix + "anticheat.enabled"));
    }

    [Fact]
    public void WithoutAHorizonBuildNothingIsWritten()
    {
        File.WriteAllText(Toml, WrittenByHorizon);
        var before = File.ReadAllText(Toml);

        Assert.Throws<UserFacingException>(() => HorizonConfig.Write(_folder,
            new Dictionary<string, string> { ["max-players"] = "8" }, program: null));
        Assert.Equal(before, File.ReadAllText(Toml));
        Assert.False(File.Exists(Path.Combine(_folder, "server.properties")));
    }

    [Theory]
    [InlineData("horizon-server: world.difficulty is \"x\": use peaceful, easy, normal, hard\n",
        "world.difficulty is \"x\": use peaceful, easy, normal, hard")]
    [InlineData("horizon-server: TOML parse error at line 8\n  |\ninvalid value: integer `70000`, expected u16\n\n",
        "invalid value: integer `70000`, expected u16")]
    [InlineData("", null)]
    public void HorizonsRefusalIsShownInItsOwnWords(string printed, string? shown) =>
        Assert.Equal(shown, HorizonConfig.LastLine(printed));

    [Theory]
    [InlineData(ServerSettingsPage.Game, true)]
    [InlineData(ServerSettingsPage.World, true)]
    [InlineData(ServerSettingsPage.Performance, true)]
    [InlineData(ServerSettingsPage.Loader, true)]
    [InlineData(ServerSettingsPage.Protection, true)]
    [InlineData(ServerSettingsPage.Crossplay, false)]
    public void HorizonGetsThePagesItsServerTomlCanSave(ServerSettingsPage page, bool offered) =>
        Assert.Equal(offered, ServerSettingsPages.IsOffered(page, ServerType.Horizon));
}

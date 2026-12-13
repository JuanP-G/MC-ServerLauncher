using System.IO;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>What the app makes of a Horizon server's folder and of what Horizon prints.</summary>
public sealed class HorizonTypeTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("hz-type").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Properties => Path.Combine(_folder, "server.properties");

    private void WriteToml() => File.WriteAllText(Path.Combine(_folder, "server.toml"),
        """
        [server]
        motd = "Hola"  # the line under the name
        port = 25599                 # the port players connect to
        whitelist = false
        [world]
        name = "mundo"
        [engine]
        resources = ""               # the prepared game files
        """);

    [Fact]
    public void ServerTomlAnswersEvenWhenHorizonHasWrittenServerProperties()
    {
        WriteToml();
        File.WriteAllText(Properties, "server-port=1\n");

        var read = new ServerPropertiesService().Read(Properties);

        Assert.Equal("25599", read["server-port"]);
        Assert.Equal("Hola", read["motd"]);
        Assert.Equal("false", read["white-list"]);
        Assert.Equal("mundo", read["level-name"]);
    }

    [Fact]
    public void ServerPropertiesIsNeverWrittenForIt()
    {
        WriteToml();

        // Its changes go to server.toml through Horizon, installed or not on this machine.
        try
        {
            new ServerPropertiesService().Update(Properties, new Dictionary<string, string> { ["server-port"] = "1" });
        }
        catch (UserFacingException)
        {
            // No Horizon build here to save it with.
        }
        Assert.False(File.Exists(Properties));
    }

    [Fact]
    public void AStrayServerTomlDoesNotChangeAJavaServer()
    {
        File.WriteAllText(Path.Combine(_folder, "server.toml"), "[server]\nport = 1\n");
        File.WriteAllText(Properties, "server-port=25570\n");

        Assert.Equal("25570", new ServerPropertiesService().Read(Properties)["server-port"]);
    }

    [Fact]
    public void ItHoldsNoBedrockPortAndOffersNoCrossplay()
    {
        WriteToml();
        var config = new ServerConfig { Type = ServerType.Horizon, FolderPath = _folder };

        Assert.Null(CrossplayService.BoundBedrockPort(config));
        Assert.Equal("Crossplay_Unsupported", CrossplayService.WhyNotKey(ServerType.Horizon));
    }

    [Fact]
    public void ItsWarningIsItsOwnAndNotPumpkins()
    {
        var key = ServerTypeCatalog.ExperimentalNoteKey(ServerType.Horizon);
        var text = McServerLauncher.Localization.Localizer.Get(key);

        Assert.NotEqual(ServerTypeCatalog.ExperimentalNoteKey(ServerType.Pumpkin), key);
        Assert.Contains("Horizon", text);
        Assert.DoesNotContain("Pumpkin", text);
    }

    [Fact]
    public void ItsReadyLineIsTheJavaOne() => Assert.True(ServerProcessManager.IsReadyLine(
        "[22:49:38] [Server thread/INFO]: Done (3.688s)! For help, type \"help\""));

    [Fact]
    public void ABuildSaysWhatItIsPreparedFrom()
    {
        var game = HorizonSetup.ReadLock(
            """
            {"minecraft":{"version":"26.3","manifest_sha1":"11f1aefe473eefba0af62e3286c33b692807b2eb",
             "server_sha1":"33680f5f2ac32864d6d7cf5e56a705fdb3e05f4c","java_major":25}}
            """);

        Assert.Equal("26.3", game.Version);
        Assert.Equal(25, game.JavaMajor);
    }

    [Theory]
    [InlineData("../x", "11f1aefe473eefba0af62e3286c33b692807b2eb")]
    [InlineData("26.3", "abc/../def")]
    public void ALockThatWouldEscapeAnAddressIsRefused(string version, string sha1)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            minecraft = new { version, manifest_sha1 = sha1, server_sha1 = sha1, java_major = 25 }
        });

        Assert.Throws<UserFacingException>(() => HorizonSetup.ReadLock(json));
    }

    [Fact]
    public void MissingSoundsAloneDoNotAskForAnotherPreparation()
    {
        const string sounds = "the sounds missing: horizon-prepare sounds";

        Assert.True(HorizonSetup.IsPrepared(1, [sounds]));
        Assert.False(HorizonSetup.IsPrepared(1, [sounds, "the block states missing: horizon-prepare"]));
        Assert.False(HorizonSetup.IsPrepared(1, []));
        Assert.False(HorizonSetup.IsPrepared(2, [sounds]));
    }

    [Fact]
    public void WhatOnlyAPlayersClientNeedsMayBeMissing()
    {
        // What --check said, word for word, of files prepared from the downloaded game alone.
        string[] downloaded =
        [
            "the built-in packs missing: horizon-prepare packs",
            "the title panorama missing: horizon-prepare panorama",
            "the Unifont glyphs missing: horizon-prepare fonts",
            "the languages missing: horizon-prepare languages",
            "the sounds missing: horizon-prepare sounds",
        ];

        Assert.True(HorizonSetup.IsPrepared(1, downloaded));
        Assert.False(HorizonSetup.IsPrepared(1,
            [.. downloaded, "the entity models missing: horizon-prepare entity-models"]));
    }

    [Fact]
    public void ProgressLinesAreRead()
    {
        Assert.Equal(0.5, HorizonSetup.ParseProgress("""{"fraction": 0.500}""").Fraction);
        Assert.Equal("no copy", HorizonSetup.ParseProgress("""{"error": "no copy"}""").Error);
        Assert.Null(HorizonSetup.ParseProgress("plain words").Message);
    }

    [Fact]
    public void TheFirstSettingsLeaveNoPanelAndNoTimedBackups()
    {
        var settings = HorizonSetup.FirstSettings("A\nB", @"C:\x\y");

        Assert.Equal(["server.motd=A B", "panel.bind=", "backups.every=0", "engine.resources=C:/x/y"], settings);
    }
}

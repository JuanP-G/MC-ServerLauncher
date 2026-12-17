using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Editing Geyser's config.yml.
/// </summary>
/// <remarks>
/// The failure mode here is silent: a wrong or missing <c>broadcast-port</c> produces a server that
/// starts, appears in the Bedrock list, and simply cannot be joined — with nothing anywhere saying
/// why. So the edits are pinned rather than eyeballed.
/// </remarks>
public class GeyserConfigTests
{
    /// <summary>
    /// The relevant part of Geyser's real shipped config, comments and all — including
    /// <c>broadcast-port</c> commented out, which is how it actually arrives.
    /// </summary>
    private const string RealConfig = """
        # --------------------------------
        # Geyser Configuration File
        # --------------------------------

        bedrock:
          # The IP address that will listen for connections.
          #address: 0.0.0.0
          # The port that will listen for connections
          port: 19132
          # Some hosting services change your Java port everytime you start the server.
          clone-remote-port: false
          # The MOTD that will be broadcasted to Minecraft: Bedrock Edition clients.
          motd1: "Geyser"
          # The port to broadcast to Bedrock clients with the MOTD that they should use to connect.
          # DO NOT uncomment and change this unless Geyser runs on a different internal port.
          # broadcast-port: 19132
          # Whether to enable PROXY protocol or not for clients.
          enable-proxy-protocol: false
        remote:
          # The IP address of the remote (Java Edition) server
          address: auto
          port: 25565
          auth-type: online

        floodgate-key-file: key.pem
        """;

    private static string[] Lines(string yaml) =>
        yaml.Replace("\r\n", "\n").Split('\n');

    private static string? ValueOf(string yaml, string key) =>
        Lines(yaml)
            .Select(l => l.TrimStart())
            .FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.Ordinal))
            ?.Split(':', 2)[1].Trim();

    // --- the two ports ---

    [Fact]
    public void SetsTheLocalPortInPlace()
    {
        var result = GeyserConfigService.SetBedrockPorts(RealConfig, 19140, 51234);

        Assert.Equal("19140", ValueOf(result, "port"));
    }

    [Fact]
    public void UncommentsBroadcastPortRatherThanAddingASecondOne()
    {
        // Geyser ships broadcast-port commented out. A naive replace would not find it, add its own
        // line, and leave the file with a commented setting and a live one disagreeing.
        var result = GeyserConfigService.SetBedrockPorts(RealConfig, 19132, 51234);

        var live = Lines(result).Count(l => l.TrimStart()
            .StartsWith("broadcast-port:", StringComparison.Ordinal));
        Assert.Equal(1, live);
        Assert.Equal("51234", ValueOf(result, "broadcast-port"));
    }

    [Fact]
    public void TheUncommentedKeyLinesUpWithItsSiblings()
    {
        // THE bug this file failed to catch. Uncommenting used to add two spaces for the "# " being
        // dropped, which is only right if the # is in column zero — and in Geyser's real config the
        // line is "  # broadcast-port: 19132", so the key came out at four spaces beside siblings at
        // two. That is not a cosmetic difference: YAML reads the extra indentation as the start of a
        // nested mapping and refuses to parse the file at all.
        //
        // Every assertion above this one uses TrimStart or ValueOf, both of which trim — so the
        // indentation was invisible to the whole suite while the config it produced was unusable.
        var result = GeyserConfigService.SetBedrockPorts(RealConfig, 19132, 51234);

        Assert.Equal(IndentOf(result, "port:"), IndentOf(result, "broadcast-port:"));
    }

    /// <summary>The leading spaces of the line holding a key.</summary>
    private static string IndentOf(string yaml, string key)
    {
        var line = Lines(yaml).First(l => l.TrimStart().StartsWith(key, StringComparison.Ordinal));
        return line[..(line.Length - line.TrimStart().Length)];
    }

    [Fact]
    public void SetsBroadcastPortWhenItIsAlreadyLive()
    {
        var once = GeyserConfigService.SetBedrockPorts(RealConfig, 19132, 51234);
        var twice = GeyserConfigService.SetBedrockPorts(once, 19132, 60000);

        Assert.Equal("60000", ValueOf(twice, "broadcast-port"));
        Assert.Equal(1, Lines(twice).Count(l => l.TrimStart().StartsWith("broadcast-port:",
            StringComparison.Ordinal)));
    }

    [Fact]
    public void RemovesBroadcastPortWhenThereIsNoLongerATunnel()
    {
        // Leaving a stale one behind would advertise a port that stopped existing.
        var withTunnel = GeyserConfigService.SetBedrockPorts(RealConfig, 19132, 51234);

        var without = GeyserConfigService.SetBedrockPorts(withTunnel, 19132, null);

        Assert.Equal(0, Lines(without).Count(l => l.TrimStart().StartsWith("broadcast-port:",
            StringComparison.Ordinal)));
    }

    // --- everything else must survive ---

    [Fact]
    public void EveryCommentIsKept()
    {
        // In Geyser's config the comments are the documentation. A YAML round-trip would strip them
        // all, and whoever opened the file next would find it bare.
        var before = Lines(RealConfig).Count(l => l.TrimStart().StartsWith('#'));

        var result = GeyserConfigService.SetBedrockPorts(RealConfig, 19140, 51234);
        var after = Lines(result).Count(l => l.TrimStart().StartsWith('#'));

        // One comment becomes the live broadcast-port line; the rest stay.
        Assert.Equal(before - 1, after);
        Assert.Contains("# Geyser Configuration File", result);
        Assert.Contains("DO NOT uncomment", result);
    }

    [Fact]
    public void OtherSettingsAreNotTouched()
    {
        var result = GeyserConfigService.SetBedrockPorts(RealConfig, 19140, 51234);

        Assert.Equal("auto", ValueOf(result, "address"));
        Assert.Equal("online", ValueOf(result, "auth-type"));
        Assert.Equal("false", ValueOf(result, "clone-remote-port"));
        Assert.Equal("key.pem", ValueOf(result, "floodgate-key-file"));
    }

    [Fact]
    public void TheRemotePortIsNotMistakenForTheBedrockOne()
    {
        // Both sections have a "port:" key. Editing the wrong one would point Geyser at the wrong
        // Java server and is exactly the mistake a whole-file search-and-replace would make.
        var result = GeyserConfigService.SetBedrockPorts(RealConfig, 19140, 51234);

        var remoteIndex = Array.FindIndex(Lines(result), l => l.TrimEnd() == "remote:");
        var remotePort = Lines(result).Skip(remoteIndex)
            .First(l => l.TrimStart().StartsWith("port:", StringComparison.Ordinal));

        Assert.Equal("  port: 25565", remotePort.TrimEnd());
    }

    // --- shapes the file can arrive in ---

    [Fact]
    public void AConfigWithNoBedrockSectionGetsOne()
    {
        var result = GeyserConfigService.SetBedrockPorts("remote:\n  address: auto\n", 19140, 51234);

        Assert.Contains("bedrock:", result);
        Assert.Equal("19140", ValueOf(result, "port"));
        Assert.Equal("51234", ValueOf(result, "broadcast-port"));
        Assert.Contains("address: auto", result);       // what was there stays
    }

    [Fact]
    public void WindowsLineEndingsAreKept()
    {
        var crlf = RealConfig.Replace("\n", "\r\n");

        var result = GeyserConfigService.SetBedrockPorts(crlf, 19140, 51234);

        Assert.Contains("\r\n", result);
        Assert.DoesNotContain(result.Replace("\r\n", ""), "\n");
    }

    [Fact]
    public void TheMinimalConfigIsEnoughToStartFrom()
    {
        // Written before Geyser has ever run, so crossplay works on the first start and not the
        // second. It must carry the two things Geyser cannot work out for itself.
        var yaml = GeyserConfigService.MinimalConfig(19140, 51234, floodgate: true);

        Assert.Equal("19140", ValueOf(yaml, "port"));
        Assert.Equal("51234", ValueOf(yaml, "broadcast-port"));

        // The authentication too. It used to be left to Geyser to detect, and it never did:
        // see GeyserAuthTests.
        Assert.Equal("floodgate", ValueOf(yaml, "auth-type"));
    }

    [Fact]
    public void TheMinimalConfigCanBePatchedAfterwards()
    {
        var yaml = GeyserConfigService.MinimalConfig(19140, 51234, floodgate: true);

        var patched = GeyserConfigService.SetBedrockPorts(yaml, 19140, 60000);

        Assert.Equal("60000", ValueOf(patched, "broadcast-port"));
        Assert.Equal(1, Lines(patched).Count(l => l.TrimStart().StartsWith("broadcast-port:",
            StringComparison.Ordinal)));
    }

    // --- the transport ---

    private static int Count(string yaml, string key) =>
        Lines(yaml).Count(l => l.TrimStart().StartsWith(key + ":", StringComparison.Ordinal));

    [Fact]
    public void TheMinimalConfigAsksForNetherNet()
    {
        // Without it Geyser listens the old way only, and Bedrock 26.60 and later cannot join,
        // which is what issue 108's author found out by editing config.yml by hand.
        var yaml = GeyserConfigService.MinimalConfig(19140, 51234, floodgate: true);

        Assert.Equal(GeyserConfigService.WantedTransport, ValueOf(yaml, "transport"));
        Assert.Equal("nethernet", ValueOf(yaml, "transport"));
    }

    [Fact]
    public void AddsTheTransportToAConfigThatLacksIt()
    {
        var result = GeyserConfigService.SetTransport(RealConfig);

        Assert.Equal(GeyserConfigService.WantedTransport, ValueOf(result, "transport"));
        Assert.Equal(1, Count(result, "transport"));
    }

    [Fact]
    public void PutsTheTransportInsideTheBedrockSection()
    {
        // The remote: section has a port too; the key has to land where Geyser reads it.
        var result = Lines(GeyserConfigService.SetTransport(RealConfig));

        var transport = Array.FindIndex(result, l => l.TrimStart().StartsWith("transport:",
            StringComparison.Ordinal));
        var bedrock = Array.FindIndex(result, l => l.StartsWith("bedrock:", StringComparison.Ordinal));
        var remote = Array.FindIndex(result, l => l.StartsWith("remote:", StringComparison.Ordinal));

        Assert.InRange(transport, bedrock + 1, remote - 1);
        Assert.StartsWith("  transport:", result[transport]);
    }

    [Theory]
    [InlineData("raknet")]
    [InlineData("\"raknet\"")]
    [InlineData("RakNet")]
    public void ReplacesTheOldTransport(string old)
    {
        var yaml = RealConfig.Replace("  port: 19132", "  port: 19132\n  transport: " + old);

        var result = GeyserConfigService.SetTransport(yaml);

        Assert.Equal(GeyserConfigService.WantedTransport, ValueOf(result, "transport"));
        Assert.Equal(1, Count(result, "transport"));
    }

    [Fact]
    public void UncommentsATransportThatShipsCommentedOut()
    {
        var yaml = RealConfig.Replace("  port: 19132", "  port: 19132\n  # transport: raknet");

        var result = GeyserConfigService.SetTransport(yaml);

        Assert.Equal(GeyserConfigService.WantedTransport, ValueOf(result, "transport"));
        Assert.Equal(1, Lines(result).Count(l => l.Contains("transport:", StringComparison.Ordinal)));
        Assert.Contains("  transport: ", result);
    }

    [Theory]
    [InlineData("nethernet")]
    [InlineData("\"nethernet\"")]
    [InlineData("nethernet # by hand")]
    public void LeavesAGoodTransportAlone(string chosen)
    {
        // A working choice is theirs, and the file must not even be rewritten.
        var yaml = RealConfig.Replace("  port: 19132", "  port: 19132\n  transport: " + chosen);

        Assert.Equal(yaml, GeyserConfigService.SetTransport(yaml));
    }

    [Theory]
    [InlineData("  transport: both")]
    [InlineData("  transport: both # RakNet too\n  webrtc-port: 0")]
    [InlineData("  transport: both\n  webrtc-port: 19132")]
    [InlineData("  transport: both\n  # webrtc-port: 19133")]
    public void ReplacesBothWhenNetherNetCannotStart(string settings)
    {
        // RakNet holds the Bedrock port, so NetherNet needs another one or Geyser skips it.
        var yaml = RealConfig.Replace("  port: 19132", "  port: 19132\n" + settings);

        Assert.Equal("nethernet", ValueOf(GeyserConfigService.SetTransport(yaml), "transport"));
    }

    [Fact]
    public void KeepsBothWhenNetherNetHasItsOwnPort()
    {
        var yaml = RealConfig.Replace("  port: 19132",
            "  port: 19132\n  transport: both\n  webrtc-port: 19133");

        Assert.Equal(yaml, GeyserConfigService.SetTransport(yaml));
    }

    [Theory]
    [InlineData("bedrock:\n  port: 19132\n", "builtin")]
    [InlineData("bedrock:\n  signaling:\n    mode: nxs\n", "nxs")]
    [InlineData("bedrock:\n  signaling:\n    mode: \"hybrid\" # both\n", "hybrid")]
    [InlineData("java:\n  auth-type: online\n", "builtin")]
    public void ReadsTheSignalingMode(string yaml, string expected)
    {
        Assert.Equal(expected, GeyserConfigService.SignalingMode(yaml));
    }

    [Fact]
    public void SettingTheTransportTwiceChangesNothingTheSecondTime()
    {
        var once = GeyserConfigService.SetTransport(RealConfig);

        Assert.Equal(once, GeyserConfigService.SetTransport(once));
    }

    [Fact]
    public void SettingTheTransportKeepsTheCommentsAndTheLineEndings()
    {
        var crlf = RealConfig.Replace("\r\n", "\n").Replace("\n", "\r\n");

        var result = GeyserConfigService.SetTransport(crlf);

        Assert.DoesNotContain(result.Replace("\r\n", ""), "\n");
        Assert.Equal(Lines(crlf).Count(l => l.TrimStart().StartsWith('#')),
                     Lines(result).Count(l => l.TrimStart().StartsWith('#')));
        Assert.Equal("online", ValueOf(result, "auth-type"));
    }

    [Fact]
    public void AFileWithoutABedrockSectionIsLeftAlone()
    {
        // Not something Geyser writes, but a hand-edited file should not be mangled.
        const string odd = "remote:\n  port: 25565\n";

        Assert.Equal(odd, GeyserConfigService.SetTransport(odd));
    }

    // --- which servers can do this at all ---

    [Theory]
    [InlineData(ServerType.Paper, true)]
    [InlineData(ServerType.Fabric, true)]
    [InlineData(ServerType.NeoForge, true)]
    [InlineData(ServerType.Forge, false)]
    [InlineData(ServerType.Vanilla, false)]
    public void OnlyTheTypesGeyserShipsForAreSupported(ServerType type, bool expected)
    {
        // Forge and Vanilla are not an omission: Geyser publishes no build for either. Pinned so
        // that adding a server type forces a decision rather than silently defaulting to "no".
        Assert.Equal(expected, GeyserConfigService.Supports(type));
        Assert.Equal(expected, GeyserConfigService.ConfigPath("/srv", type) is not null);
    }

    [Theory]
    [InlineData(ServerType.Fabric, true)]
    [InlineData(ServerType.NeoForge, true)]
    [InlineData(ServerType.Paper, false)]
    public void FloodgateComesFromTheOnlySourceThatHasIt(ServerType type, bool fromModrinth)
    {
        // Not a preference between two equivalent sources. Modrinth's "floodgate" is
        // GeyserMC/Floodgate-Modded — Fabric and NeoForge only — while the Spigot build that Paper
        // needs exists solely on GeyserMC's own downloads site. Asking the wrong one returns
        // nothing, which is how the first version of this would have failed on Paper: the very
        // server type most people would choose for crossplay.
        Assert.Equal(fromModrinth, CrossplayService.FloodgateComesFromModrinth(type));
    }

    [Fact]
    public void EverySupportedTypeHasAFloodgateSource()
    {
        // Whatever the answer is, there has to be one: a server with Geyser and no Floodgate turns
        // every Bedrock player away unless they own Minecraft Java, which reads as crossplay being
        // broken rather than half-installed.
        foreach (var type in GeyserConfigService.SupportedTypes)
        {
            // Modrinth carries the modded builds; the Bukkit family takes the Spigot build from
            // GeyserMC's own site. Every supported type has to fall on one side or the other.
            var modded = CrossplayService.FloodgateComesFromModrinth(type);
            Assert.True(modded || ServerTypeCatalog.IsPluginBased(type),
                $"{type} no tiene fuente de Floodgate definida");
        }
    }

    [Fact]
    public void EverySupportedTypeHasAConfigPathInTheRightPlace()
    {
        foreach (var type in GeyserConfigService.SupportedTypes)
        {
            var path = GeyserConfigService.ConfigPath("/srv", type);
            Assert.NotNull(path);

            // Plugins live under plugins/, mods under config/ — getting these the wrong way round
            // writes a file Geyser never reads, and crossplay fails with a correct-looking config.
            Assert.Contains(ServerTypeCatalog.IsPluginBased(type) ? "plugins" : "config", path!);
        }
    }

    [Fact]
    public void TheBukkitFamilyShareOneGeyserFolder()
    {
        // Not an oversight: Paper and Purpur run the same Geyser-Spigot build, so they read the
        // same config.yml. Giving Purpur a folder of its own would leave Geyser reading Paper's.
        Assert.Equal(GeyserConfigService.ConfigPath("/srv", ServerType.Paper),
                     GeyserConfigService.ConfigPath("/srv", ServerType.Purpur));

        // The mod loaders genuinely differ, and must not be collapsed together the same way.
        Assert.NotEqual(GeyserConfigService.ConfigPath("/srv", ServerType.Fabric),
                        GeyserConfigService.ConfigPath("/srv", ServerType.NeoForge));
    }
}

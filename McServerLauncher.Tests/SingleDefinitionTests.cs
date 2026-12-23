using System.IO;
using System.Text.RegularExpressions;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Things that were written twice or more (audit issue #164) and now have one home. Each gate reads
/// the sources and fails when a second copy appears, naming where.
/// </summary>
public class SingleDefinitionTests
{
    /// <summary>The app's C# lines that are not comments, as (file name, line number, text).</summary>
    internal static IEnumerable<(string File, int Line, string Text)> AppCodeLines() =>
        AppSources()
            .SelectMany(f => File.ReadLines(f).Select((text, i) => (File: Path.GetFileName(f), Line: i + 1, Text: text)))
            .Where(x => !x.Text.TrimStart().StartsWith("//", StringComparison.Ordinal));

    private static IEnumerable<string> AppSources()
    {
        var root = Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher");
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{separator}obj{separator}") && !f.Contains($"{separator}bin{separator}"));
    }

    private static void OnlyIn(string pattern, params string[] allowed)
    {
        var regex = new Regex(pattern);
        var offenders = AppCodeLines()
            .Where(x => !allowed.Contains(x.File) && regex.IsMatch(x.Text))
            .Select(x => $"{x.File}:{x.Line}")
            .ToList();

        Assert.True(offenders.Count == 0, $"'{pattern}' has a second copy in: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void TheFirewallProtocolNumbersAreWrittenOnce() =>
        OnlyIn(@"\b(Tcp|Udp)\s*=\s*(6|17)\b", "WindowsFirewallService.cs");

    [Fact]
    public void TheMinecraftPacketFormatIsWrittenByOnePieceOfCode() =>
        OnlyIn(@"\bvoid Write(VarInt|String)\(Stream\b", "MinecraftWire.cs");

    [Fact]
    public void TheHeapMarginsAreWrittenOnce() =>
        OnlyIn(@"(HeapFreeRatio|G1PeriodicGCInterval)=\d");

    [Fact]
    public void AConsoleLineIsCutOnce_HoweverManyDetectorsAsk()
    {
        var line = "[12:00:00] [Server thread/INFO]: System chat: Alice joined the game";

        var first = ConsoleLineClassifier.MessageBody(line);

        Assert.Equal("Alice joined the game", first);
        Assert.Same(first, ConsoleLineClassifier.MessageBody(line));
    }

    [Fact]
    public void TheRememberedCutNeverAnswersForAnotherLine()
    {
        var alice = "[12:00:00 INFO]: Alice joined the game";
        var bob = "[12:00:01 INFO]: Bob left the game";

        Assert.Equal("Alice joined the game", ConsoleLineClassifier.MessageBody(alice));
        Assert.Equal("Bob left the game", ConsoleLineClassifier.MessageBody(bob));
        Assert.Equal("Alice joined the game", ConsoleLineClassifier.MessageBody(alice));
        Assert.Null(ConsoleLineClassifier.MessageBody("no prefix here"));
        Assert.Null(ConsoleLineClassifier.MessageBody("no prefix here"));
    }

    [Fact]
    public void ServerFoldersAreDeletedByOnePieceOfCode() =>
        OnlyIn(@"EnumerateDirectories\((RootDirectory|Root)\)", "PerServerFolders.cs");

    [Fact]
    public void ACacheIsPrunedByOnePieceOfCode() => OnlyIn(@"\bvoid PruneOnce\(", "DiskCache.cs");

    [Fact]
    public void TheDistanceDefaultsAreWrittenOnce()
    {
        OnlyIn(@"""(view|simulation)-distance"",\s*10\b");
        OnlyIn(@"\?\s*n\s*:\s*10\b");
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData("-3", -3)]
    [InlineData("", 7)]
    [InlineData("far", 7)]
    [InlineData(null, 7)]
    public void ANumberOfServerPropertiesFallsBackWhenItIsNotOne(string? raw, int expected)
    {
        var props = new Dictionary<string, string>();
        if (raw is not null) props["view-distance"] = raw;

        Assert.Equal(expected, ServerPropertiesService.GetInt(props, "view-distance", 7));
    }

    [Fact]
    public void RereadingPortAndInfoIsOneCall()
    {
        var path = Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher", "ViewModels", "ServerViewModel.cs");
        var pairs = Regex.Matches(File.ReadAllText(path), @"RefreshPort\(\);\s+RefreshInfo\(\);");

        Assert.Single(pairs);
    }

    [Fact]
    public void TheRunningVersionIsReadFromTheAssemblyOnce() =>
        OnlyIn(@"GetName\(\)\.Version", "Changelog.cs", "CrashLog.cs");

    [Fact]
    public void TheSettingsReachTheStaticHoldersThroughOneDoor() =>
        OnlyIn(@"\b(NotificationPreferences\.Global|PlayerHistoryPreferences\.Current|MemoryPreferences\.\w+)\s*=[^=]",
            "AppPreferences.cs");

    [Fact]
    public void AListsCollectionIsFollowedByOnePieceOfCode() =>
        OnlyIn(@"==\s*ItemsControl\.ItemsSourceProperty", "ItemsSourceWatcher.cs");

    private static string Style(string name) => File.ReadAllText(
        Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher", "Styles", name));

    [Fact]
    public void AListOfLeftOutButtonsIsWrittenOncePerStyleFile()
    {
        foreach (var name in new[] { "Shared.axaml", "Motion.axaml" })
            Assert.Single(Regex.Matches(Style(name), @"Selector=""Button(:not\(\.\w+\))+"));
    }

    [Fact]
    public void NoAnimationIsWrittenTwice()
    {
        // The name of a shared one and what it applies to aside, no two may say the same.
        var bodies = Regex.Matches(Style("Motion.axaml"), @"<Animation\s.*?</Animation>", RegexOptions.Singleline)
            .Select(m => Regex.Replace(m.Value, @"x:\w+=""\w+""", ""))
            .Select(a => Regex.Replace(a, @"\s+", ""))
            .ToList();

        Assert.NotEmpty(bodies);
        Assert.Equal(bodies.Count, bodies.Distinct().Count());
    }
}

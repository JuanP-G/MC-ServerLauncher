using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// The two characters Paper refuses to run from, and the silence they used to fail in.
/// </summary>
/// <remarks>
/// A NeoForge server living in a folder called <c>Java+Bedrock</c> worked for weeks. Converted to
/// Paper it exited instantly on every start, three times, and the one line explaining why was in
/// English and buried under two more attempts. Both facts below were checked against a real Paper
/// 26.2 jar rather than taken from documentation.
/// </remarks>
public class BukkitPathTests
{
    [Theory]
    [InlineData(@"C:\Users\JPG\Downloads\Java+Bedrock", '+')]
    [InlineData(@"C:\servers\wow!\survival", '!')]
    [InlineData(@"C:\Users\JPG\Downloads\Java-Bedrock", null)]
    [InlineData(@"C:\servers\survival", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TheOffendingCharacterIsFound(string? path, char? expected) =>
        Assert.Equal(expected, BukkitPathRule.OffendingCharacter(path));

    [Fact]
    public void AParentFolderCountsToo()
    {
        // The check is on the working directory, so a "+" anywhere above the server rejects it just
        // the same — and that one is far harder to spot, because the server's own name looks fine.
        Assert.Equal('+', BukkitPathRule.OffendingCharacter(@"C:\my+stuff\servers\survival"));
    }

    [Fact]
    public void OnlyThePluginFamilyCares()
    {
        const string path = @"C:\Users\JPG\Downloads\Java+Bedrock";

        Assert.True(BukkitPathRule.Rejects(path, ServerType.Paper));
        Assert.True(BukkitPathRule.Rejects(path, ServerType.Purpur));

        // This is the whole shape of the bug: the folder worked for months under a mod loader and
        // stopped working the moment it became Paper, with nothing linking the two.
        Assert.False(BukkitPathRule.Rejects(path, ServerType.NeoForge));
        Assert.False(BukkitPathRule.Rejects(path, ServerType.Fabric));
        Assert.False(BukkitPathRule.Rejects(path, ServerType.Forge));
        Assert.False(BukkitPathRule.Rejects(path, ServerType.Vanilla));
    }

    [Fact]
    public void BothRefusalsAreRecognised()
    {
        // Two different programs, two different wordings, both observed from a real Paper jar:
        // Paperclip rejects "!" before the server exists, CraftBukkit rejects "+" once it does.
        Assert.True(BukkitPathRule.IsPathRejection(
            "Cannot run server in a directory with ! or + in the pathname. Please rename the affected folders and try again."));
        Assert.True(BukkitPathRule.IsPathRejection(
            "Paperclip may not run in a directory containing '!'. Please rename the affected folder."));
    }

    [Fact]
    public void OrdinaryLinesAreNot()
    {
        Assert.False(BukkitPathRule.IsPathRejection("[14:14:55 INFO]: Done (17.000s)! For help, type \"help\""));
        Assert.False(BukkitPathRule.IsPathRejection("Starting org.bukkit.craftbukkit.Main"));
        Assert.False(BukkitPathRule.IsPathRejection(""));
    }

    /// <summary>
    /// Builds a real path for whichever OS is running.
    /// </summary>
    /// <remarks>
    /// Written out as "C:\a\b" these tests passed on Windows and failed on Linux, where a backslash
    /// is an ordinary character and the whole string is one file name — so "the parent folder"
    /// cases were not testing what they claimed to.
    /// </remarks>
    private static string Path_(params string[] parts) =>
        Path.Combine(new[] { Path.GetTempPath() }.Concat(parts).ToArray());

    [Fact]
    public void RenamingIsOnlyOfferedForTheServersOwnFolder()
    {
        Assert.True(BukkitPathRule.IsInServerFolderName(Path_("servers", "Java+Bedrock (paper)")));
        Assert.True(BukkitPathRule.IsInServerFolderName(Path_("servers", "wow!")));

        // The character is above the server: renaming that folder would move everything else under
        // it too, which is not the app's to decide.
        Assert.False(BukkitPathRule.IsInServerFolderName(Path_("my+stuff", "servers", "survival")));
        Assert.False(BukkitPathRule.IsInServerFolderName(Path_("servers", "survival")));
    }

    [Fact]
    public void TheSuggestedNameReplacesTheCharacterRatherThanDroppingIt()
    {
        // "JavaBedrock" reads like a typo; "Java-Bedrock" reads like the name that was meant.
        var suggested = BukkitPathRule.SuggestCleanPath(Path_("servers", "Java+Bedrock (paper)"));

        Assert.Equal("Java-Bedrock (paper)", Path.GetFileName(suggested));
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path_("servers")), Path.GetDirectoryName(suggested));
    }

    [Fact]
    public void NothingIsSuggestedWhenThereIsNothingToFixOrItIsNotOurs()
    {
        Assert.Null(BukkitPathRule.SuggestCleanPath(Path_("servers", "survival")));
        Assert.Null(BukkitPathRule.SuggestCleanPath(Path_("my+stuff", "servers", "survival")));
        Assert.Null(BukkitPathRule.SuggestCleanPath(null));
    }

    [Fact]
    public void TheRenameStringsExistInEveryLanguage()
    {
        string[] keys =
        {
            "Msg_BukkitPathRenameTitle", "Msg_BukkitPathRenameConfirm",
            "Msg_BukkitPathRenamedFmt", "Msg_BukkitPathTargetExists", "Msg_NotRetryingFinal",
        };

        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (var lang in new[] { "es", "en", "pt", "fr", "de" })
            {
                System.Globalization.CultureInfo.CurrentUICulture =
                    System.Globalization.CultureInfo.GetCultureInfo(lang);

                foreach (var key in keys)
                {
                    var value = McServerLauncher.Localization.Localizer.Get(key);
                    Assert.False(string.IsNullOrWhiteSpace(value) || value == key, $"falta {key} en {lang}");
                }
            }
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public void TheExplanationExistsInEveryLanguage()
    {
        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (var lang in new[] { "es", "en", "pt", "fr", "de" })
            {
                System.Globalization.CultureInfo.CurrentUICulture =
                    System.Globalization.CultureInfo.GetCultureInfo(lang);

                foreach (var key in new[] { "Msg_BukkitPathFmt", "Msg_BukkitPathUnknown" })
                {
                    var value = McServerLauncher.Localization.Localizer.Get(key);
                    Assert.False(string.IsNullOrWhiteSpace(value) || value == key, $"falta {key} en {lang}");
                }

                // The explanation is written to the same console it is read from; if it matched
                // itself the warning would feed on its own output.
                Assert.False(BukkitPathRule.IsPathRejection(
                    string.Format(McServerLauncher.Localization.Localizer.Get("Msg_BukkitPathFmt"), '+')));
            }
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public void ReadingAConsoleLineCopiesNothing()
    {
        // Asked of every line a server prints; it used to lower-case each one into a new string.
        const string line = "[12:00:00] [Server thread/INFO]: Done (3.2s)! For help, type \"help\"";
        BukkitPathRule.IsPathRejection(line);   // warmed up

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) BukkitPathRule.IsPathRejection(line);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(BukkitPathRule.IsPathRejection("You CANNOT RUN SERVER IN A DIRECTORY WITH ! in its path"));
    }
}

namespace McServerLauncher.Tests;

/// <summary>
/// The Windows installer writes into a folder the user chose, which may hold files that are not the
/// app's: it must not clear it.
/// </summary>
public class InstallerScriptTests
{
    [Fact]
    public void TheInstallerDeletesNothingBeforeCopying()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "McServerLauncher.sln")))
            folder = folder.Parent;
        Assert.NotNull(folder);

        var lines = File.ReadAllLines(Path.Combine(folder.FullName, "installer", "MC-ServerLauncher.iss"))
            .Select(line => line.Trim())
            .ToList();

        Assert.Contains("[Files]", lines);
        Assert.DoesNotContain("[InstallDelete]", lines, StringComparer.OrdinalIgnoreCase);
    }
}

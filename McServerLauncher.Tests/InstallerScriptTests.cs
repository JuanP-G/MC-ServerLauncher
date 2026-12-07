namespace McServerLauncher.Tests;

/// <summary>
/// The Windows installer writes into a folder the user chose, which may hold files that are not the
/// app's: it must not clear it, only remove what an earlier install of its own wrote.
/// </summary>
public class InstallerScriptTests
{
    [Fact]
    public void TheInstallerRecordsItsFilesInsteadOfClearingTheFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "McServerLauncher.sln")))
            folder = folder.Parent;
        Assert.NotNull(folder);

        var lines = File.ReadAllLines(Path.Combine(folder.FullName, "installer", "MC-ServerLauncher.iss"))
            .Select(line => line.Trim())
            .ToList();

        // Every file the installer writes goes on the record the next update cleans up from.
        var files = lines.SkipWhile(line => line != "[Files]").Skip(1)
            .TakeWhile(line => !line.StartsWith('['))
            .Where(line => line.StartsWith("Source:", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(files);
        Assert.All(files, line => Assert.Contains("AfterInstall: RememberFile", line));
        Assert.DoesNotContain("[InstallDelete]", lines, StringComparer.OrdinalIgnoreCase);
    }
}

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
        var lines = File.ReadAllLines(Path.Combine(RepositoryRoot(), "installer", "MC-ServerLauncher.iss"))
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

    /// <summary>
    /// Inno Setup reads <c>{{</c> as one brace and leaves <c>}}</c> as two, so the key it registers ends in
    /// two closing braces. The winget manifests said one, and a moderator caught it.
    /// </summary>
    [Fact]
    public void EveryWingetManifestNamesTheKeyTheInstallerRegisters()
    {
        var root = RepositoryRoot();
        var appId = File.ReadAllLines(Path.Combine(root, "installer", "MC-ServerLauncher.iss"))
            .Single(line => line.StartsWith("AppId=", StringComparison.Ordinal))["AppId=".Length..];
        var productCode = appId.Trim().Replace("{{", "{") + "_is1";

        var manifests = Directory.GetFiles(
            Path.Combine(root, "installer", "winget"), "*.installer.yaml", SearchOption.AllDirectories);
        Assert.NotEmpty(manifests);
        Assert.All(manifests, path => Assert.Contains($"ProductCode: '{productCode}'", File.ReadAllText(path)));
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "McServerLauncher.sln")))
            folder = folder.Parent;
        Assert.NotNull(folder);
        return folder.FullName;
    }
}

using System.Globalization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// An exception nobody caught leaves a file behind instead of nothing.
/// </summary>
/// <remarks>
/// The app had no global handler: a crash closed it without a word and left its servers running
/// with nothing to stop them.
/// </remarks>
public class CrashLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mcl-crash-" + Guid.NewGuid()
        .ToString("N"));

    /// <summary>
    /// The tests exercise code that writes crash files (a broken modpack), and only the newest are
    /// kept: a run used to fill the user's own folder and push their real ones out of it.
    /// </summary>
    [Fact]
    public void TheTestsDoNotWriteInTheUsersFolder() =>
        Assert.False(CrashLog.Folder.StartsWith(AppPaths.DataDir, FilePaths.Comparison), CrashLog.Folder);

    [Fact]
    public void TheCrashIsWrittenDownWithWhereItCameFrom()
    {
        var path = CrashLog.WriteTo(_dir, "UI", new InvalidOperationException("something broke"));

        Assert.NotNull(path);
        var text = File.ReadAllText(path!);
        Assert.Contains("UI", text);
        Assert.Contains("something broke", text);
        Assert.Contains("MC Server Launcher", text);
    }

    [Fact]
    public void TheFileNameCountsYearsTheSameOnEveryPc()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("th-TH");   // Buddhist years: 2569 for 2026
        try
        {
            var path = CrashLog.WriteTo(_dir, "UI", new Exception("x"));

            var year = DateTime.Now.Year.ToString(CultureInfo.InvariantCulture);
            Assert.StartsWith("crash-" + year, Path.GetFileName(path!));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void OnlyTheNewestAreKept()
    {
        Directory.CreateDirectory(_dir);
        for (var i = 0; i < CrashLog.Keep + 5; i++)
            File.WriteAllText(Path.Combine(_dir, $"crash-20200101-0000{i:00}-000.log"), "old");

        // Its own folder, not the shared one: a test running beside it writes there, between the
        // pruning and the count.
        CrashLog.WriteTo(_dir, "Task", new Exception("new"));

        Assert.Equal(CrashLog.Keep, Directory.GetFiles(_dir, "crash-*.log").Length);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }
}

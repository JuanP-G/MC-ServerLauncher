using System.Runtime.CompilerServices;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Points what the app writes on its own at a temporary folder, before any test runs.</summary>
/// <remarks>
/// A test cannot do this for itself: the folder is one for the whole process and the collections run
/// in parallel, so whoever swaps it takes in what the others write meanwhile.
/// </remarks>
internal static class TestDataFolders
{
    [ModuleInitializer]
    internal static void UseTemporaryFolders()
    {
        var folder = Path.Combine(Path.GetTempPath(), "mcl-test-logs-" + Guid.NewGuid().ToString("N"));
        CrashLog.Folder = folder;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(folder, recursive: true); } catch { /* never created, or best-effort */ }
        };
    }
}

using McServerLauncher.Services;

namespace MediaRecorder;

/// <summary>
/// Keeps the recorder away from the data of whoever runs it: servers, settings, logs and the Playit account.
/// </summary>
/// <remarks>
/// The app finds its folders through the user's profile, and several classes fix theirs the first time they
/// are used, so they cannot all be replaced from here. record.py starts this process with the profile pointing
/// at a temporary folder instead, and this checks that it did: started any other way, nothing is recorded.
/// </remarks>
internal static class Isolation
{
    /// <summary>The variable record.py says the temporary home in.</summary>
    private const string HomeVariable = "MEDIA_RECORDER_HOME";

    /// <summary>False, saying why, when the app would use the real folders of this user.</summary>
    /// <param name="home">The temporary home. record.py deletes it.</param>
    public static bool Enter(out string home)
    {
        home = Environment.GetEnvironmentVariable(HomeVariable) ?? "";
        if (home.Length == 0 || !Directory.Exists(home))
        {
            Console.Error.WriteLine("Run it through record.py, which gives it a temporary home to work in.");
            return false;
        }
        home = Path.GetFullPath(home);

        foreach (var folder in new[]
                 {
                     AppPaths.DataDir, Path.GetTempPath(),
                     Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                 })
        {
            if (IsInside(home, folder)) continue;
            Console.Error.WriteLine($"Refusing to record: the app would use '{folder}', outside the temporary home.");
            return false;
        }

        ForgetInstalledPlayit(home);
        return true;
    }

    private static bool IsInside(string home, string folder) =>
        Path.IsPathFullyQualified(folder)
        && Path.GetFullPath(folder).StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Playit agent installed on the machine keeps its key in a folder of every user, which a temporary
    /// home does not move, and is a system service. Neither is looked at.
    /// </summary>
    private static void ForgetInstalledPlayit(string home)
    {
        var tomls = Hidden.Get<string[]>(typeof(PlayitKeys), null, "TomlPaths");
        for (var i = 0; i < tomls.Length; i++) tomls[i] = Path.Combine(home, "no-playit", $"{i}.toml");

        // It asks the system again only when the last time is old, and this one never will be.
        Hidden.Set(PlayitManager.Shared, "_lastRefresh", DateTime.UtcNow.AddDays(30));
    }
}

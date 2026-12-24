using System.Diagnostics;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// The script that swaps the macOS bundle, actually run, with stand-ins for the tools only a Mac has.
/// </summary>
/// <remarks>
/// The app has already exited when it runs, so whatever goes wrong inside it, the one thing it owes
/// is to leave a working app on screen. Skipped where there is no bash.
/// </remarks>
public class MacUpdateScriptTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "mcl-macupdate-" + Guid.NewGuid().ToString("N"));

    private string Bundle => Path.Combine(_root, "MC Server Launcher.app");
    private string Dmg => Path.Combine(_root, "update", "MC-ServerLauncher.dmg");
    private string Mounts => Path.Combine(_root, "mounts");
    private string Opened => Path.Combine(_root, "opened.txt");

    public MacUpdateScriptTests()
    {
        Directory.CreateDirectory(Bundle);
        File.WriteAllText(Path.Combine(Bundle, "version"), "old");
        Directory.CreateDirectory(Path.GetDirectoryName(Dmg)!);
        File.WriteAllText(Dmg, "disk image");
        Directory.CreateDirectory(Mounts);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temporary folder */ }
    }

    [Fact]
    public void AnImageThatDoesNotMountStillReopensTheAppAndLeavesNothingBehind()
    {
        if (Run(attachFails: true, copyFails: false) is not { } output) return;

        Assert.True(File.Exists(Opened), "the app was not reopened: " + output);
        Assert.Equal("old", Installed());
        Assert.Empty(Directory.EnumerateFileSystemEntries(Mounts));
        Assert.False(File.Exists(Dmg));
    }

    [Fact]
    public void AGoodImageReplacesTheBundleAndOpensIt()
    {
        if (Run(attachFails: false, copyFails: false) is not { } output) return;

        Assert.True(File.Exists(Opened), output);
        Assert.Equal("new", Installed());
        Assert.Equal([Bundle], Directory.EnumerateDirectories(_root, "*.app*"));
    }

    [Fact]
    public void ACopyThatFailsPutsTheOldBundleBack()
    {
        if (Run(attachFails: false, copyFails: true) is not { } output) return;

        Assert.True(File.Exists(Opened), output);
        Assert.Equal("old", Installed());
        Assert.Equal([Bundle], Directory.EnumerateDirectories(_root, "*.app*"));
    }

    private string Installed() => File.ReadAllText(Path.Combine(Bundle, "version"));

    /// <summary>Runs the script; null when there is no bash to run it with.</summary>
    private string? Run(bool attachFails, bool copyFails)
    {
        var bash = !OperatingSystem.IsWindows() ? "/bin/bash" : @"C:\Program Files\Git\bin\bash.exe";
        if (!File.Exists(bash)) return null;

        var bin = Path.Combine(_root, "bin");
        Directory.CreateDirectory(bin);
        // "hdiutil attach <dmg> ... -mountpoint <dir>": the new bundle appears in the mount point.
        Stub(bin, "hdiutil", attachFails
            ? "[ \"$1\" = attach ] && exit 1"
            : """
              if [ "$1" = attach ]; then
                mount="${@: -1}"; mkdir "$mount/MC Server Launcher.app"
                printf new > "$mount/MC Server Launcher.app/version"
              else
                rm -rf "$3"/* "$2"/*
              fi
              """);
        Stub(bin, "pgrep", "exit 1");
        Stub(bin, "ditto", copyFails ? "mkdir \"$2\"; exit 1" : "cp -R \"$1\" \"$2\"");
        Stub(bin, "xattr", "exit 0");
        Stub(bin, "open", $"printf '%s' \"$1\" > '{Posix(Opened)}'");

        var script = Path.Combine(_root, "update", "mcsl-update.sh");
        File.WriteAllText(script, SelfUpdater.BuildMacUpdateScript(Posix(Bundle), Posix(Dmg)));

        var info = new ProcessStartInfo(bash)
        {
            ArgumentList = { "-c", $"PATH='{Posix(bin)}':\"$PATH\" TMPDIR='{Posix(Mounts)}' bash '{Posix(script)}'" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(60_000));
        return output;
    }

    private static void Stub(string bin, string name, string body)
    {
        var file = Path.Combine(bin, name);
        File.WriteAllText(file, "#!/bin/bash\n" + body.ReplaceLineEndings("\n") + "\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>A Windows path as bash wants to see it: /c/Users/... rather than C:\Users\...</summary>
    private static string Posix(string path)
    {
        if (!OperatingSystem.IsWindows()) return path;
        var forward = path.Replace('\\', '/');
        return "/" + char.ToLowerInvariant(forward[0]) + forward[2..];
    }
}

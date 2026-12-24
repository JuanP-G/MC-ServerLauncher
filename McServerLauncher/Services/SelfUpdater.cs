using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Replaces the running application with an already downloaded and verified package, then restarts
/// it — the same "press Update and it just happens" behaviour on every platform.
/// <para>
/// Each platform ships differently, so each is applied differently: Windows runs the silent
/// installer, Linux swaps the AppImage file the app is running from, and macOS mounts the .dmg and
/// replaces the .app bundle. What they share is the shape: nothing is touched until a complete,
/// package, verified by checksum and by the publisher's signature, exists on disk, and any failure
/// leaves the current install working.
/// </para>
/// </summary>
public static class SelfUpdater
{
    /// <summary>Why an in-place update isn't possible here, or null when it is.</summary>
    /// <remarks>
    /// Not every install can replace itself: an AppImage moved into <c>/opt</c> by root, a macOS
    /// bundle in a read-only location, or the app started straight from <c>dotnet run</c>. Those
    /// cases fall back to opening the release page, which is what every platform but Windows used
    /// to do unconditionally.
    /// </remarks>
    public static string? Blocker
    {
        get
        {
            if (OperatingSystem.IsWindows()) return null;
            if (OperatingSystem.IsLinux())
                return AppImagePath is null ? Localizer.Get("Msg_UpdateNotAppImage") : null;
            if (OperatingSystem.IsMacOS())
                return AppBundlePath is null ? Localizer.Get("Msg_UpdateNotBundle") : null;
            return Localizer.Get("Msg_UpdateUnsupportedPlatform");
        }
    }

    public static bool CanUpdateInPlace => Blocker is null;

    /// <summary>The start of the name of every folder a package is downloaded into.</summary>
    internal const string PackageFolderPrefix = "mcsl-";

    /// <summary>
    /// Deletes the folders earlier updates downloaded into, once they are a day old.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The installer has to stay where it is while it runs — it is what replaces this app — so its
    /// folder cannot be removed by the copy that started it. Nothing removed it later either, and
    /// each update left one behind in the temporary folder, a few dozen megabytes apiece.
    /// </para>
    /// <para>
    /// Only folders named exactly as <see cref="Path.GetRandomFileName"/> names them after the
    /// prefix, and only a day old: a folder of another program's, or an update running right now,
    /// is never touched.
    /// </para>
    /// </remarks>
    internal static void DeleteOldPackages(string tempRoot, DateTime nowUtc)
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(tempRoot, PackageFolderPrefix + "*"))
            {
                var rest = Path.GetFileName(dir)[PackageFolderPrefix.Length..];
                if (!System.Text.RegularExpressions.Regex.IsMatch(rest,
                    "^[a-z0-9]{8}\\.[a-z0-9]{3}$")) continue;
                if (nowUtc - Directory.GetLastWriteTimeUtc(dir) < TimeSpan.FromDays(1)) continue;

                try { Directory.Delete(dir, recursive: true); }
                catch { /* in use, or not ours to delete after all */ }
            }
        }
        catch (Exception ex)
        {
            Safe.Note("Update", "old update folders could not be listed for cleaning", ex);
            // A temporary folder that cannot be listed is not worth failing a start over.
        }
    }

    /// <summary>What to call the downloaded package on disk.</summary>
    public static string PackageFileName(string? assetName) =>
        string.IsNullOrWhiteSpace(assetName)
            ? OperatingSystem.IsWindows() ? "MC-ServerLauncher-Setup.exe"
                : OperatingSystem.IsLinux() ? "MC-ServerLauncher.AppImage"
                : "MC-ServerLauncher.dmg"
            : Path.GetFileName(assetName);

    /// <summary>
    /// Applies <paramref name="package"/> and relaunches. The caller must have verified its
    /// checksum and signature (that is what <see cref="AppUpdateCoordinator.VerifiedPackage"/> is)
    /// and stopped the servers first.
    /// </summary>
    /// <remarks>
    /// The package sat on disk between that verification and now, in a folder the user can write to,
    /// so each platform checks it once more at the point of use: Windows in the helper that runs the
    /// installer (see <see cref="UpdateHelper"/>), Linux on the copy it is about to move into place.
    /// macOS does not: its script runs as the user and replaces an app the user can already replace,
    /// so there is no privilege for a swapped file to gain.
    /// </remarks>
    public static async Task ApplyAsync(AppUpdateCoordinator.VerifiedPackage package)
    {
        if (OperatingSystem.IsWindows()) ApplyWindows(package);
        else if (OperatingSystem.IsLinux()) await ApplyLinuxAsync(package);
        else if (OperatingSystem.IsMacOS()) ApplyMacOs(package.Path);
        else throw new PlatformNotSupportedException();
    }

    // --- Windows -------------------------------------------------------------------------------

    private static void ApplyWindows(AppUpdateCoordinator.VerifiedPackage package)
    {
        // A second copy of this app waits for THIS one to exit before running the installer, which
        // is what keeps the installer from racing the elevation prompt, and runs it holding the file
        // after checking it again: see UpdateHelper for why this is not a script in the temp folder.
        var (file, leading) = UpdateHelper.SelfCommand();
        var psi = new ProcessStartInfo { FileName = file, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in leading) psi.ArgumentList.Add(arg);
        psi.ArgumentList.Add(UpdateHelper.Switch);
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        psi.ArgumentList.Add(package.Sha256);
        psi.ArgumentList.Add(package.Path);

        Process.Start(psi);
    }

    // --- Linux ---------------------------------------------------------------------------------

    /// <summary>The AppImage this process runs from, or null when it isn't one.</summary>
    /// <remarks>The AppImage runtime exports APPIMAGE as the absolute path of the file itself.</remarks>
    private static string? AppImagePath
    {
        get
        {
            var path = Environment.GetEnvironmentVariable("APPIMAGE");
            return !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
        }
    }

    [SupportedOSPlatform("linux")]
    private static async Task ApplyLinuxAsync(AppUpdateCoordinator.VerifiedPackage verified)
    {
        var package = verified.Path;
        var target = AppImagePath ?? throw new UserFacingException(Localizer.Get("Msg_UpdateNotAppImage"));

        // Renaming over a running AppImage is safe: the running process keeps the old inode alive
        // and carries on from it, while the directory entry already points at the new build.
        // The staged copy sits beside the target so the rename stays on one filesystem — a
        // cross-device move degrades into a copy, and a copy can be interrupted halfway.
        var staged = Path.Combine(Path.GetDirectoryName(target)!,
            "." + Path.GetFileName(target) + ".new-" + Environment.ProcessId);

        try
        {
            File.Copy(package, staged, overwrite: true);

            // The copy is what gets installed, so it is the copy that is checked: a package swapped
            // after it was verified is caught here, and what was verified is not read again.
            await DownloadVerifier.VerifyAsync(staged, verified.Sha256, HashAlgorithmName.SHA256);
            FileModes.MakeExecutable(staged);

            File.Move(staged, target, overwrite: true);
        }
        catch (UserFacingException)
        {
            // The checksum no longer matches: VerifyAsync deleted the copy, and the AppImage in
            // use was never touched.
            try { if (File.Exists(staged)) File.Delete(staged); } catch { /* best-effort */ }
            throw;
        }
        catch (Exception ex)
        {
            try { if (File.Exists(staged)) File.Delete(staged); } catch { /* best-effort */ }
            // The AppImage in use was never touched, so the app still runs: say why and let the
            // caller offer the download page instead.
            throw new UserFacingException(
                Localizer.Format("Msg_UpdateCannotReplaceFmt",
                    target, ErrorMessages.Describe(ex)), ex);
        }

        Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = false });
    }

    // --- macOS ---------------------------------------------------------------------------------

    /// <summary>The .app bundle this process runs from, or null when it isn't inside one.</summary>
    private static string? AppBundlePath
    {
        get
        {
            // …/MC Server Launcher.app/Contents/MacOS/McServerLauncher
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (var i = 0; i < 4 && dir is not null; i++, dir = dir.Parent)
                if (dir.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    return dir.FullName;
            return null;
        }
    }

    [SupportedOSPlatform("macos")]
    private static void ApplyMacOs(string dmg)
    {
        var bundle = AppBundlePath ?? throw new UserFacingException(Localizer.Get("Msg_UpdateNotBundle"));

        // A bundle can't replace itself from inside while it runs, so a detached script does it
        // once this process is gone. It swaps by rename and puts the old bundle back if the copy
        // fails, so an interrupted update can never leave the user with no app at all.
        var script = Path.Combine(Path.GetDirectoryName(dmg)!, "mcsl-update.sh");
        File.WriteAllText(script, BuildMacUpdateScript(bundle, dmg));
        File.SetUnixFileMode(script,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Process.Start(new ProcessStartInfo
        {
            FileName = "/bin/bash",
            ArgumentList = { script },
            UseShellExecute = false
        });
    }

    /// <summary>The script that swaps the bundle once this process is gone.</summary>
    /// <remarks>
    /// A function of its own so its syntax can be checked without a Mac: a typo here would only
    /// ever surface as an update that silently did nothing, on someone else's machine.
    /// </remarks>
    internal static string BuildMacUpdateScript(string bundle, string dmg) =>
        $"""
        #!/bin/bash
        APP={Quote(bundle)}
        DMG={Quote(dmg)}
        MOUNT=$(mktemp -d)
        BAK="$APP.old-$$"

        # Wait for the app that launched us to exit (give up after a minute).
        for _ in $(seq 1 60); do
          pgrep -x McServerLauncher >/dev/null || break
          sleep 1
        done

        # An image that does not mount leaves the app as it was. This script is all that is running by
        # now, so it opens it again, and drops the package: pressing Update downloads it anew.
        if ! hdiutil attach "$DMG" -nobrowse -quiet -mountpoint "$MOUNT"; then
          rmdir "$MOUNT" 2>/dev/null
          rm -f "$DMG"
          open "$APP"
          exit 1
        fi
        NEW=$(find "$MOUNT" -maxdepth 1 -name '*.app' -print -quit)

        if [ -n "$NEW" ] && mv "$APP" "$BAK"; then
          if ditto "$NEW" "$APP"; then
            xattr -dr com.apple.quarantine "$APP" 2>/dev/null
            rm -rf "$BAK"
          else
            rm -rf "$APP"
            mv "$BAK" "$APP"      # rollback: the old version beats no version
          fi
        fi

        hdiutil detach "$MOUNT" -quiet || true
        rmdir "$MOUNT" 2>/dev/null
        open "$APP"
        """.ReplaceLineEndings("\n");   // bash does not read CRLF, and a Windows checkout has it

    /// <summary>Single-quotes a path for the shell, so spaces in "MC Server Launcher.app" survive.</summary>
    private static string Quote(string path) => "'" + path.Replace("'", "'\\''") + "'";
}

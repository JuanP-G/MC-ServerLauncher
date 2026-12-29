using System.IO;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// The key of the Playit the user installed, read once with administrator permission because they asked to
/// see the names of its tunnels.
/// </summary>
/// <remarks>
/// <para>
/// A last resort, and only from a button: since agent 1.1.0 Playit keeps that key for administrators, its
/// service does not tell the names or the kinds of its tunnels, and Playit's API lists for a key only the
/// tunnels of its own agent. If Playit offers another way some day, this should go.
/// </para>
/// <para>
/// Nothing of Playit's is changed. The file is read by a program of the system, which hands it over a pipe
/// (Windows) or its output (Linux): it is never on disk in the clear. The app keeps a copy encrypted like its own
/// key (<see cref="SecretProtector"/>), until the user or Playit's refusal makes it forget it.
/// </para>
/// </remarks>
public static class PlayitInstalledKey
{
    private const int LongestFile = 64 * 1024;

    /// <summary>Long enough to find the password; it only bounds a prompt nobody answers.</summary>
    private static readonly TimeSpan LinuxPrompt = TimeSpan.FromMinutes(2);

    /// <summary>Whether this system has a way to ask for that permission.</summary>
    public static bool CanAsk => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    /// <summary>
    /// Asks for the key, checks it and keeps it in the settings. Using it is
    /// <see cref="PlayitKeys.SetInstalledKey"/>'s.
    /// </summary>
    /// <param name="settings">Where it is kept.</param>
    /// <param name="service">Writes it down, encrypted.</param>
    /// <param name="runningAgent">The agent the installed service says it is, or "" when it did not say.</param>
    /// <param name="read">Reads it as administrator: <see cref="ReadAsAdministratorAsync"/>.</param>
    /// <param name="agentOf">Asks Playit which agent a key is of; throws when it refuses it.</param>
    /// <returns>False when it could not be encrypted: it works until the app closes.</returns>
    /// <exception cref="OperationCanceledException">The user declined.</exception>
    /// <exception cref="UserFacingException">There is no usable key.</exception>
    public static async Task<bool> UnlockAsync(AppSettings settings, AppSettingsService service, string runningAgent,
        Func<Task<string?>> read, Func<string, Task<string>> agentOf)
    {
        if (await read() is not { Length: > 0 } key)
            throw new UserFacingException(Localizer.Get("Pa_Unlock_NoKey"));

        // Checked before it is kept: a key of another agent would put that one's tunnels under this one.
        string agent;
        try { agent = await agentOf(key); }
        // A request that ran out of time ends as a cancelled one, and nobody declined anything.
        catch (OperationCanceledException e) { throw new TimeoutException(null, e); }
        if (runningAgent.Length > 0 && agent != runningAgent)
            throw new UserFacingException(Localizer.Get("Pa_Unlock_OtherAgent"));

        settings.PlayitInstalledSecretKey = key;
        settings.PlayitInstalledAgentId = agent;
        service.Save(settings);
        return !service.LastSaveCouldNotProtectKey;
    }

    /// <summary>Forgets the copy. The installed Playit is left alone.</summary>
    public static void Forget(AppSettings settings, AppSettingsService service)
    {
        settings.PlayitInstalledSecretKey = null;
        settings.PlayitInstalledAgentId = null;
        service.Save(settings);
        // Each save keeps the file before it as a backup, which would still have the key.
        service.Save(settings);
    }

    /// <summary>
    /// Whether the copy no longer belongs to the installed Playit: Playit refuses it, or the service runs
    /// another agent, because it was linked again since.
    /// </summary>
    internal static bool IsStale(AppSettings settings, bool refused, string runningAgent) =>
        !string.IsNullOrWhiteSpace(settings.PlayitInstalledSecretKey)
        && (refused || (runningAgent.Length > 0 && settings.PlayitInstalledAgentId != runningAgent));

    /// <summary>Has the system read the service's key file, which makes it ask the user. Null without a key.</summary>
    /// <exception cref="OperationCanceledException">The user declined.</exception>
    public static async Task<string?> ReadAsAdministratorAsync()
    {
        var text = OperatingSystem.IsWindows() ? await ReadWindowsAsync(PlayitKeys.ServiceFile, WindowsElevation.RunCmd)
            : OperatingSystem.IsLinux() ? await Task.Run(() => ReadLinux(PlayitKeys.ServiceFile))
            : null;
        return text is null ? null : PlayitKeys.KeyOf(text.Split('\n'));
    }

    /// <summary>Reads <paramref name="file"/> with a command that writes it to a pipe of this process.</summary>
    /// <param name="file">The file. Its path goes into a command line, so an odd one is refused.</param>
    /// <param name="runCmd">Runs <c>cmd.exe</c> with these arguments and returns its exit code.</param>
    [SupportedOSPlatform("windows")]
    internal static async Task<string?> ReadWindowsAsync(string file, Func<string, int> runCmd)
    {
        if (file.IndexOfAny(['"', '%', '^', '&', '|', '<', '>', '!']) >= 0) return null;

        var name = "mcsl-playit-" + Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);
        using var stop = new CancellationTokenSource();
        var reading = ReadToEndAsync(pipe, stop.Token);
        try
        {
            var code = await Task.Run(() => runCmd($"/d /c type \"{file}\" > \\\\.\\pipe\\{name}"));
            // What was written is in the pipe by now, or never will be.
            stop.CancelAfter(TimeSpan.FromSeconds(code == 0 ? 5 : 0));
            return await reading is { } text && code == 0 ? text : null;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return null; }
        finally
        {
            await stop.CancelAsync();
            try { await reading; } catch { /* already told */ }
        }
    }

    private static async Task<string> ReadToEndAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await pipe.WaitForConnectionAsync(ct);
        using var text = new MemoryStream();
        var buffer = new byte[4096];
        while (text.Length < LongestFile && await pipe.ReadAsync(buffer, ct) is > 0 and var read)
            text.Write(buffer, 0, read);
        return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length);
    }

    private static string? ReadLinux(string file)
    {
        var r = ProcessRunner.Run("pkexec", ["cat", file], LinuxPrompt);
        // 126: the prompt was closed; 127: not allowed, or there is no way to ask.
        if (r.ExitCode == 126) throw new OperationCanceledException("The administrator prompt was declined.");
        return r.ExitCode == 0 ? r.Output : null;
    }
}

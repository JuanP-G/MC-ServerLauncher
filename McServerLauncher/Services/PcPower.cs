namespace McServerLauncher.Services;

/// <summary>Switches the computer off, the way its own menu does.</summary>
/// <remarks>
/// <para>
/// Windows is asked without <c>/f</c> and with a time of zero on purpose: any other time implies
/// <c>/f</c>, which closes the other programs without letting them save. So a program with something
/// unsaved can keep the computer on, and that is the right way round.
/// </para>
/// <para>
/// Linux goes through systemd, which lets the person sitting at the computer do it without a password.
/// It does not ask the programs of the desktop first: what they have not saved is lost.
/// </para>
/// <para>
/// macOS is asked through its System Events, which closes the open programs the way the Apple menu does,
/// so one with something unsaved can keep the computer on. A program may only talk to System Events once
/// the user has allowed it, in a window that waits for an answer: see <see cref="AskPermissionAsync"/>.
/// </para>
/// <para>
/// Nothing calls this but the app itself as it starts (see <c>App.StartApp</c>): a test or a recording
/// that got here would switch off the computer it runs on.
/// </para>
/// </remarks>
public static class PcPower
{
    /// <summary>More than either command takes to say yes or no.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    /// <summary>For somebody to read macOS's question and answer it.</summary>
    private static readonly TimeSpan PermissionDeadline = TimeSpan.FromMinutes(5);

    /// <summary>Whether this computer can be switched off from here.</summary>
    public static bool IsSupported { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || HasSystemd();

    /// <summary>Asks the system to switch the computer off.</summary>
    /// <returns>Null when it accepted; otherwise, what it said.</returns>
    public static Task<string?> TurnOffAsync() => Task.Run(() =>
    {
        var (file, arguments) = Command(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), Environment.SystemDirectory);
        return Refusal(ProcessRunner.Run(file, arguments, Deadline));
    });

    /// <summary>
    /// Makes sure macOS will let the app switch the computer off, which has it ask the user the first time.
    /// </summary>
    /// <remarks>
    /// Meant for when the option is switched on, with the user there to answer. Left for the end of the
    /// night, the question would wait for somebody who is asleep, and the computer would stay on.
    /// </remarks>
    /// <returns>Null when it may; otherwise, what macOS said.</returns>
    public static Task<string?> AskPermissionAsync() => Task.Run(() =>
    {
        var (file, arguments) = PermissionCommand();
        return Refusal(ProcessRunner.Run(file, arguments, PermissionDeadline));
    });

    /// <summary>Asks System Events for something harmless: the permission is for all it can do.</summary>
    internal static (string File, string[] Arguments) PermissionCommand() => TellSystemEvents("get name of startup disk");

    /// <summary>The command of each system.</summary>
    internal static (string File, string[] Arguments) Command(bool windows, bool mac, string systemDirectory) =>
        windows ? (Path.Combine(systemDirectory, "shutdown.exe"), ["/s", "/t", "0"])
        : mac ? TellSystemEvents("shut down")
        : ("systemctl", ["poweroff", "--no-ask-password"]);

    private static (string File, string[] Arguments) TellSystemEvents(string what) =>
        ("/usr/bin/osascript", ["-e", $"tell application \"System Events\" to {what}"]);

    /// <summary>What the command said when it refused, or null when it did not.</summary>
    internal static string? Refusal(ProcessRunner.Result result)
    {
        if (result.ExitCode == 0) return null;

        var said = result.Error.Trim();
        if (said.Length == 0) said = result.Output.Trim();
        return said.Length > 0 ? said : result.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The folder systemd makes when it is the one running the system: its own way of saying so.</summary>
    private static bool HasSystemd() => OperatingSystem.IsLinux() && Directory.Exists("/run/systemd/system");
}

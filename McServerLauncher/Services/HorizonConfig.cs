using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// <c>server.toml</c>, the file a Horizon server is configured with, seen through the
/// <c>server.properties</c> names the rest of the app already speaks.
/// </summary>
/// <remarks>
/// <para>
/// Horizon writes <c>server.properties</c> from this file before every start, so a value changed in
/// that one is lost: the app reads here and writes here, never there.
/// </para>
/// <para>
/// Reading uses the same plain <c>key = value</c> reader as <see cref="PumpkinConfig"/>. Writing is
/// left to Horizon's own <c>config set</c>, which knows every key and its range, keeps the file's
/// comments, and saves all the values of one call or none of them. The app never rewrites a file it
/// only partly understands, with one narrow exception: <c>config set</c> does not take the
/// <see cref="ProtectionKeys"/>, so the app changes their single lines and has Horizon read the file
/// back.
/// </para>
/// </remarks>
public static class HorizonConfig
{
    /// <summary>The file's name, in the server's folder.</summary>
    public const string FileName = "server.toml";

    /// <summary>
    /// Marks a key the settings page keeps that is a <c>server.toml</c> key with no
    /// <c>server.properties</c> name, such as <c>toml:engine.parallel_tick</c>.
    /// </summary>
    /// <remarks>A prefix and not the dot alone: vanilla has dotted keys of its own (<c>rcon.port</c>).</remarks>
    public const string TomlPrefix = "toml:";

    /// <summary>The <c>server.toml</c> keys with no <c>server.properties</c> name that the app edits.</summary>
    public static readonly IReadOnlyList<string> EngineKeys = ["engine.parallel_tick", "engine.low_memory"];

    /// <summary>The anticheat's checks, each a table of its own: <c>[anticheat.combat]</c> and so on.</summary>
    public static readonly IReadOnlyList<string> Checks = ["combat", "ground", "timer", "prediction"];

    /// <summary>What the app edits of one check: whether it runs and at what level it acts.</summary>
    public static readonly IReadOnlyList<string> CheckKeys = ["enabled", "setback", "alert", "kick", "ban_after"];

    /// <summary>
    /// The settings of Horizon's own protections, its anticheat and its chat filter. <c>config set</c>
    /// does not know them ("is not a setting"), so the app writes their lines itself. An empty value
    /// means "no line": the server's own default.
    /// </summary>
    public static readonly IReadOnlyList<string> ProtectionKeys =
    [
        "anticheat.enabled", "anticheat.alerts",
        .. Checks.SelectMany(check => CheckKeys.Select(key => $"anticheat.{check}.{key}")),
        "chat_filter.enabled", "chat_filter.mute_after", "chat_filter.mute_minutes",
        "chat_filter.tempban_after", "chat_filter.tempban_hours", "chat_filter.window_minutes",
    ];

    /// <summary>The <c>server.properties</c> keys that have a name of their own in <c>server.toml</c>.</summary>
    /// <remarks>
    /// One table for reading and writing. Any other key goes to the <c>[properties]</c> table, which
    /// Horizon copies into <c>server.properties</c> as it is; a key from this table must never go
    /// there as well, or the two would fight over the value.
    /// </remarks>
    internal static readonly IReadOnlyDictionary<string, string> TomlKeys =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["motd"] = "server.motd",
            ["server-port"] = "server.port",
            ["server-ip"] = "server.bind",
            ["max-players"] = "server.max_players",
            ["online-mode"] = "server.online_mode",
            ["white-list"] = "server.whitelist",
            ["enforce-whitelist"] = "server.enforce_whitelist",
            ["view-distance"] = "server.view_distance",
            ["simulation-distance"] = "server.simulation_distance",
            [ServerPropertiesService.LevelNameKey] = "world.name",
            ["level-seed"] = "world.seed",
            ["gamemode"] = "world.game_mode",
            ["difficulty"] = "world.difficulty",
            ["hardcore"] = "world.hardcore",
            ["level-type"] = "world.level_type",
            ["generator-settings"] = "world.generator_settings",
            ["generate-structures"] = "world.generate_structures",
        };

    /// <summary>The values Horizon starts from when the file leaves one out or leaves it empty.</summary>
    private static readonly IReadOnlyDictionary<string, string> Defaults =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["server-port"] = "25565",
            ["motd"] = ServerPropertiesService.DefaultMotd,
            ["max-players"] = "20",
            ["white-list"] = "true",
            ["online-mode"] = "true",
            [ServerPropertiesService.LevelNameKey] = ServerPropertiesService.DefaultLevelName,
        };

    /// <summary>The path of <c>server.toml</c> in a server folder.</summary>
    public static string PathIn(string folder) => Path.Combine(folder, FileName);

    /// <summary>
    /// Whether <paramref name="folder"/> is a Horizon server's. A <c>server.toml</c> alone is not
    /// enough, the name is too common: it has to say where the game files are, as Horizon's does.
    /// </summary>
    public static bool IsServerFolder(string? folder) =>
        !string.IsNullOrEmpty(folder) && PumpkinConfig.Read(PathIn(folder)).ContainsKey("engine.resources");

    /// <summary>Whether <c>server.toml</c> answers for the <c>server.properties</c> at this path.</summary>
    public static bool StandsInFor(string propertiesPath) =>
        string.Equals(Path.GetFileName(propertiesPath), "server.properties", StringComparison.OrdinalIgnoreCase)
        && IsServerFolder(Path.GetDirectoryName(propertiesPath));

    /// <summary>What the server will run with, under the names <c>server.properties</c> uses.</summary>
    /// <remarks>
    /// Three layers, the later ones winning: the <c>server.properties</c> Horizon wrote at the last
    /// start (vanilla's values for everything <c>server.toml</c> leaves out), the <c>[properties]</c>
    /// table, and the keys <c>server.toml</c> has names for. A value saved since the last start is
    /// therefore already what is shown. The <see cref="EngineKeys"/> and <see cref="ProtectionKeys"/> come along under
    /// <see cref="TomlPrefix"/>. The MOTD is given in <c>server.properties</c> form, escapes and all,
    /// as everything that reads one expects.
    /// </remarks>
    public static Dictionary<string, string> ReadAsProperties(string folder)
    {
        var result = ServerPropertiesService.ReadFile(Path.Combine(folder, "server.properties"));
        var toml = PumpkinConfig.Read(PathIn(folder));

        const string table = "properties.";
        foreach (var (key, value) in toml)
            if (key.StartsWith(table, StringComparison.Ordinal) && !TomlKeys.ContainsKey(key[table.Length..]))
                result[key[table.Length..]] = value;

        foreach (var (property, tomlKey) in TomlKeys)
        {
            var hasValue = toml.TryGetValue(tomlKey, out var value);
            if (Defaults.TryGetValue(property, out var fallback) && (!hasValue || value!.Length == 0))
                result[property] = fallback;
            else if (hasValue)
                result[property] = property == "motd" ? MotdDocument.ToPropertiesText(value!) : value!;
        }

        foreach (var key in EngineKeys.Concat(ProtectionKeys))
            if (toml.TryGetValue(key, out var value)) result[TomlPrefix + key] = value;

        return result;
    }

    /// <summary>
    /// The <c>KEY=VALUE</c> arguments of <c>config set</c> for <paramref name="changes"/>, given
    /// under their <c>server.properties</c> names. The <see cref="ProtectionKeys"/> are left out: one of
    /// them would have Horizon refuse the whole call.
    /// </summary>
    internal static List<string> SetArguments(IEnumerable<KeyValuePair<string, string>> changes)
    {
        var args = new List<string>();
        foreach (var (key, raw) in changes)
        {
            if (ProtectionOf(key) is not null) continue;

            string tomlKey;
            if (key.StartsWith(TomlPrefix, StringComparison.Ordinal)) tomlKey = key[TomlPrefix.Length..];
            else if (TomlKeys.TryGetValue(key, out var named)) tomlKey = named;
            else tomlKey = "properties." + ServerPropertiesService.SanitizeValue(key);

            // The page keeps the MOTD escaped, the way server.properties holds it; the TOML file holds
            // the real characters, line break included.
            var value = string.Equals(key, "motd", StringComparison.OrdinalIgnoreCase)
                ? MotdDocument.FromProperties(raw).ToCodes()
                : ServerPropertiesService.SanitizeValue(raw);

            args.Add(tomlKey + "=" + value);
        }
        return args;
    }

    /// <summary>
    /// Saves <paramref name="changes"/>, given under their <c>server.properties</c> names, into the
    /// <c>server.toml</c> of <paramref name="folder"/> with Horizon's <c>config set</c>.
    /// </summary>
    /// <remarks>
    /// One call for every value: Horizon checks them all first and writes none if one is wrong. A
    /// running server takes some of them at once and the rest at its next start. The
    /// <see cref="ProtectionKeys"/> are written by the app and then checked with <c>config</c>; if Horizon
    /// does not accept the file, it goes back to what it held before the call.
    /// </remarks>
    /// <exception cref="UserFacingException">
    /// No Horizon build is installed to run, or Horizon refused a value: its own words are kept.
    /// </exception>
    public static void Write(string folder, IDictionary<string, string> changes) =>
        Write(folder, changes, changes.Count == 0 ? null : ProgramFor(folder));

    /// <summary><see cref="Write(string, IDictionary{string, string})"/> with the program given.</summary>
    internal static void Write(string folder, IDictionary<string, string> changes, string? program)
    {
        if (changes.Count == 0) return;
        if (program is null) throw new UserFacingException(Localizer.Get("Msg_HorizonBuildMissing"));

        var lines = changes
            .Where(c => ProtectionOf(c.Key) is not null)
            .Select(c => (Name: ProtectionOf(c.Key)!, c.Value))
            .ToList();
        var before = lines.Count > 0 ? File.ReadAllText(PathIn(folder)) : null;

        var values = SetArguments(changes);
        List<string> set = ["--dir", folder, "config", "set", .. values];
        if (before is null)
        {
            if (values.Count > 0) Ask(program, set);
            return;
        }

        // These lines first: config set can then only run on a file Horizon has accepted, so a running
        // server is never told a value the file does not end up holding.
        try
        {
            var text = before;
            foreach (var (name, value) in lines)
            {
                var dot = name.LastIndexOf('.');
                text = SetKey(text, name[..dot], name[(dot + 1)..], value);
            }
            File.WriteAllText(PathIn(folder), text);
            Ask(program, ["--dir", folder, "config"]);
            if (values.Count > 0) Ask(program, set);
        }
        catch (Exception ex) when (ex is UserFacingException or IOException or UnauthorizedAccessException)
        {
            File.WriteAllText(PathIn(folder), before);
            throw;
        }
    }

    /// <summary>Runs Horizon and throws its own words if it says no.</summary>
    private static void Ask(string program, IReadOnlyList<string> args)
    {
        var (code, message) = Run(program, args);
        if (code != 0)
            throw new UserFacingException(Localizer.Format("Msg_HorizonConfigRefusedFmt", message));
    }

    /// <summary>The <see cref="ProtectionKeys"/> entry a page's key stands for, or <c>null</c>.</summary>
    private static string? ProtectionOf(string key) =>
        key.StartsWith(TomlPrefix, StringComparison.Ordinal) && ProtectionKeys.Contains(key[TomlPrefix.Length..])
            ? key[TomlPrefix.Length..]
            : null;

    /// <summary>
    /// <paramref name="toml"/> with <paramref name="key"/> of <c>[<paramref name="table"/>]</c> set to
    /// <paramref name="value"/>, or taken out when the value is empty, and nothing else touched. The
    /// table is added at the end if the file only has it commented out, as Horizon writes it.
    /// </summary>
    /// <param name="toml">The text of the file.</param>
    /// <param name="table">The table that holds the key, without the brackets.</param>
    /// <param name="key">The key to set inside that table.</param>
    /// <param name="value">A switch (<c>true</c>, <c>false</c>), a whole number, or empty.</param>
    /// <exception cref="ArgumentException">Anything else: these keys hold nothing else.</exception>
    internal static string SetKey(string toml, string table, string key, string value)
    {
        if (value.Length > 0 && value is not ("true" or "false") && !value.All(char.IsAsciiDigit))
            throw new ArgumentException($"Not a switch or a whole number: {value}", nameof(value));

        var newline = toml.Contains("\r\n") ? "\r\n" : "\n";
        var lines = toml.Split(newline).ToList();
        var assignment = new Regex($@"^(\s*{Regex.Escape(key)}\s*=\s*)([^#\s][^#]*?)(\s*(#.*)?)$");

        var header = -1;
        var inString = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            var quotes = (line.Length - line.Replace("\"\"\"", string.Empty).Length) / 3;
            if (!inString)
            {
                if (header < 0)
                {
                    if (line.Split('#')[0].TrimEnd() == $"[{table}]") header = i;
                }
                else if (line.StartsWith('['))
                {
                    break;
                }
                else if (assignment.Match(lines[i]) is { Success: true } found)
                {
                    if (value.Length == 0) lines.RemoveAt(i);
                    else lines[i] = found.Groups[1].Value + value + found.Groups[3].Value;
                    return string.Join(newline, lines);
                }
            }
            if (quotes % 2 == 1) inString = !inString;
        }

        if (value.Length == 0) return toml;

        if (header >= 0)
        {
            lines.Insert(header + 1, $"{key} = {value}");
            return string.Join(newline, lines);
        }

        return toml.TrimEnd('\r', '\n') + newline + newline + $"[{table}]" + newline + $"{key} = {value}" + newline;
    }

    /// <summary>
    /// The Horizon program to run <c>config set</c> with: the build whose game files the server uses,
    /// else the newest one installed. Every build reads and writes the same file.
    /// </summary>
    internal static string? ProgramFor(string folder)
    {
        var resources = PumpkinConfig.Read(PathIn(folder)).GetValueOrDefault("engine.resources", string.Empty);
        var tag = Path.GetFileName(resources.TrimEnd('/', '\\'));
        try
        {
            if (tag.Length > 0 && new HorizonInstall().FindServer(tag) is { } own) return own;
        }
        catch (UserFacingException)
        {
            // Not a name a build could have: fall through to any installed one.
        }

        var versions = AppPaths.In("horizon", "versions");
        if (!Directory.Exists(versions)) return null;
        return Directory.EnumerateDirectories(versions)
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .Select(dir => Directory.EnumerateFiles(dir, HorizonInstall.ServerExecutableName,
                SearchOption.AllDirectories).FirstOrDefault())
            .FirstOrDefault(path => path is not null);
    }

    /// <summary>How long <c>config set</c> may take.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Runs Horizon to its end and gives its exit code and the last line it wrote.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Synchronous, so never call it from the UI thread: it holds the caller until Horizon ends.
    /// <see cref="ServerPropertiesService.UpdateAsync"/> runs it on another one. <c>config set</c> only edits
    /// a file and is done in well under a second; one that hangs is killed after <see cref="Timeout"/>.
    /// </para>
    /// <para>
    /// The reading is under the same deadline: a stream ends when the last process that has it open
    /// closes it, so a child Horizon left behind would otherwise hold the caller for as long as it lived.
    /// Horizon itself did end, so its exit code and what it wrote are given all the same.
    /// </para>
    /// </remarks>
    internal static (int Code, string Message) Run(string program, IReadOnlyList<string> args) =>
        Run(program, args, Timeout);

    /// <summary><see cref="Run(string, IReadOnlyList{string})"/> with the deadline given.</summary>
    internal static (int Code, string Message) Run(string program, IReadOnlyList<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = program,
            WorkingDirectory = Path.GetDirectoryName(program)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        var clock = Stopwatch.StartNew();
        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            throw new UserFacingException(Localizer.Format("Msg_HorizonConfigRefusedFmt", ErrorMessages.Describe(ex)));
        }
        if (process is null) throw new UserFacingException(Localizer.Get("Msg_HorizonBuildMissing"));

        using (process)
        {
            process.StandardInput.Close();
            var output = new StringBuilder();
            var error = new StringBuilder();
            Task[] reading = [ReadInto(output, process.StandardOutput), ReadInto(error, process.StandardError)];
            if (!process.WaitForExit(timeout))
            {
                Stop(process);
                throw new UserFacingException(Localizer.Format("Msg_HorizonConfigRefusedFmt",
                    Localizer.Get("Msg_HorizonConfigTimeout")));
            }

            var left = timeout - clock.Elapsed;
            if (!Task.WaitAll(reading, left > LeastReading ? left : LeastReading))
                Stop(process);   // Windows still finds the child; elsewhere it has no parent left to be found by

            return (process.ExitCode, LastLine(TextOf(error)) ?? LastLine(TextOf(output)) ?? string.Empty);
        }
    }

    /// <summary>
    /// The least the reading gets once Horizon has ended, for when it ends right at its deadline: what it
    /// wrote is already there, and only has to be picked up.
    /// </summary>
    private static readonly TimeSpan LeastReading = TimeSpan.FromMilliseconds(500);

    /// <summary>Reads <paramref name="reader"/> to its end into <paramref name="text"/>. Never fails.</summary>
    /// <remarks>
    /// On a thread of its own: with the thread pool busy, what a quick program wrote can arrive seconds
    /// late. It closes the stream itself, since nobody waits for it past the deadline.
    /// </remarks>
    private static Task ReadInto(StringBuilder text, StreamReader reader) => Task.Factory.StartNew(() =>
    {
        try
        {
            using (reader)
            {
                var buffer = new char[1024];
                int read;
                while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                    lock (text) text.Append(buffer, 0, read);
            }
        }
        catch (Exception ex) { Safe.Note("Horizon", "what a program wrote could not be read to its end", ex); }
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static string TextOf(StringBuilder text)
    {
        lock (text) return text.ToString();
    }

    private static void Stop(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (Exception ex) { Safe.Note("Horizon", "a program could not be stopped", ex); }
    }

    /// <summary>
    /// The last line worth showing, without the program's name it starts with
    /// (<c>horizon-server: world.difficulty is "x": use ...</c>).
    /// </summary>
    internal static string? LastLine(string text)
    {
        var line = text.Split('\n').Select(l => AnsiEscapes.Strip(l).Trim()).LastOrDefault(l => l.Length > 0);
        if (line is null) return null;
        const string prefix = "horizon-server:";
        return line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? line[prefix.Length..].Trim() : line;
    }
}

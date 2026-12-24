using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// The arguments a Java server is started with: the memory flags, the ones the app adds by itself,
/// the user's own and what to run. Native servers take none of this.
/// </summary>
internal static class JavaServerArguments
{
    /// <param name="config">The server to start.</param>
    /// <param name="javaMajor">The Java it starts on. 0 when it could not be read.</param>
    /// <param name="memoryFlags">The memory flags; null for Manual mode's <c>-Xms</c>/<c>-Xmx</c>.
    /// They go first, so the user's extra arguments, which come after, still win.</param>
    internal static List<string> BuildJavaArgumentList(ServerConfig config, int javaMajor,
        IReadOnlyList<string>? memoryFlags = null)
    {
        var args = new List<string>();
        args.AddRange(memoryFlags ?? MemoryProfile.ManualFlags(config));
        args.AddRange(ImpliedJvmFlags(javaMajor, config.ExtraJvmArgs));
        args.AddRange(ConsoleEncodingFlags(config.ExtraJvmArgs));
        args.AddRange(NoWindowFlags(config.ExtraJvmArgs));
        args.AddRange(JavaCommandLine.Split(config.ExtraJvmArgs));

        // Modern Forge (1.17+) and every NeoForge build have no runnable server jar: they launch via
        // an args file the installer generates (win_args.txt on Windows, unix_args.txt elsewhere).
        if (!string.IsNullOrWhiteSpace(config.ForgeArgs) && ResolveForgeArgsFile(config) is { } argsFile)
            args.Add("@" + argsFile);
        else
        {
            args.Add("-jar");
            args.Add(config.JarFile);
        }

        args.Add("nogui");
        return args;
    }

    /// <summary>
    /// Keeps the server from opening windows of its own. Some mods show one when something is wrong
    /// and wait for an answer: nothing in the app would say why the server never finishes starting.
    /// Without windows the mod fails instead, and the console says so.
    /// </summary>
    internal static IReadOnlyList<string> NoWindowFlags(string? extraArgs) =>
        extraArgs?.Contains("-Djava.awt.headless", StringComparison.Ordinal) == true
            ? []
            : ["-Djava.awt.headless=true"];

    /// <summary>
    /// Makes Java write its console in UTF-8, which is what the app reads. On Windows it otherwise uses
    /// the system code page, and anything outside it (Russian, Chinese...) arrives broken.
    /// </summary>
    /// <remarks>
    /// <c>stdout.encoding</c> is the name from Java 19 and <c>sun.stdout.encoding</c> the one before it.
    /// A <c>-D</c> property a JVM does not know is simply ignored, so no version gate is needed.
    /// A property the user already set in the extra arguments is left alone.
    /// </remarks>
    internal static IReadOnlyList<string> ConsoleEncodingFlags(string? extraArgs) =>
        new[] { "stdout.encoding", "stderr.encoding", "sun.stdout.encoding", "sun.stderr.encoding" }
            .Where(name => extraArgs?.Contains($"-D{name}=", StringComparison.Ordinal) != true)
            .Select(name => $"-D{name}=UTF-8")
            .ToList();

    /// <summary>The same arguments as one line, as the console shows them.</summary>
    internal static string BuildJavaArguments(ServerConfig config, int javaMajor,
        IReadOnlyList<string>? memoryFlags = null) =>
        JavaCommandLine.Display(BuildJavaArgumentList(config, javaMajor, memoryFlags));

    /// <summary>
    /// JVM flags the app adds by itself, because the warning they answer is its to fix.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>--enable-native-access=ALL-UNNAMED</c>, from Java 22. Mods that load native code through
    /// JNA — Distant Horizons, OSHI inside half a dozen others — make the JVM print a block of
    /// "restricted method" warnings on every start, and that block says outright that a future
    /// release will <em>block</em> the call instead of warning about it. The server would then stop
    /// working on a Java update with no change of its own. This is the flag the warning itself asks
    /// for; the app is the one building the command line, so the app adds it.
    /// </para>
    /// <para>
    /// Only from 22, where the warning exists and the flag is final: an option a JVM does not
    /// recognise stops it from starting at all, which is a much worse outcome than any warning.
    /// And never over the user's own: if the extra arguments already set it, theirs stands.
    /// </para>
    /// <para>
    /// Deliberately <em>not</em> here: <c>--sun-misc-unsafe-memory-access=allow</c>, which would
    /// quieten the "terminally deprecated method" lines. Its accepted values are scheduled to change
    /// release by release, and a value a later JVM refuses would stop the server starting over what
    /// is, today, a cosmetic warning about a library's code.
    /// </para>
    /// </remarks>
    internal static IReadOnlyList<string> ImpliedJvmFlags(int javaMajor, string? extraArgs)
    {
        var flags = new List<string>();

        if (javaMajor >= 22 &&
            extraArgs?.Contains("--enable-native-access", StringComparison.OrdinalIgnoreCase) != true)
            flags.Add("--enable-native-access=ALL-UNNAMED");

        return flags;
    }

    /// <summary>
    /// Locates the launch args file relative to the server folder (so it can be passed as
    /// <c>@&lt;relative-path&gt;</c> with the working directory set to the folder). Tries the exact
    /// version dir first, then any other under the same loader. Returns null if not found.
    /// </summary>
    /// <remarks>
    /// Forge and NeoForge keep this file in the same shape under different maven coordinates, so
    /// the root comes from <see cref="LoaderPaths"/> rather than being spelled out here — this used
    /// to hardcode Forge's, which is precisely how a second loader ends up installable but not
    /// startable.
    /// </remarks>
    internal static string? ResolveForgeArgsFile(ServerConfig config)
    {
        var argName = LoaderPaths.ArgsFileName;
        var root = LoaderPaths.LibrariesRoot(config.FolderPath, config.Type);
        if (root is null || !Directory.Exists(root))
            return null;

        var exact = Path.Combine(root, config.ForgeArgs, argName);
        if (File.Exists(exact))
            return Path.GetRelativePath(config.FolderPath, exact);

        foreach (var dir in Directory.GetDirectories(root))
        {
            var candidate = Path.Combine(dir, argName);
            if (File.Exists(candidate))
                return Path.GetRelativePath(config.FolderPath, candidate);
        }
        return null;
    }
}

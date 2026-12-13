using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Moves a Horizon server from one build to another, and back.
/// </summary>
/// <remarks>
/// <para>
/// A server points at its build twice: <see cref="ServerConfig.ModLoaderVersion"/> says which program
/// starts it, and <c>engine.resources</c> in its <c>server.toml</c> which game files that program
/// reads. Both move together, or neither does.
/// </para>
/// <para>
/// Nothing here downloads: <see cref="HorizonSetup.EnsureReadyAsync"/> has the new build ready before
/// the server is touched, and the one gone back to is already on disk.
/// </para>
/// </remarks>
public sealed partial class HorizonUpdate
{
    private const string ResourcesKey = "engine.resources";

    /// <summary>The name of the world's copy made before an update.</summary>
    public const string BeforeUpdate = "before-update";

    /// <summary>
    /// The one made before going back. Its own name: that world is already the newer build's, and must not
    /// pass for the copy from before the update.
    /// </summary>
    public const string BeforeGoingBack = "before-rollback";

    private readonly Func<string, string?> _findServer;
    private readonly Func<string, string> _resourcesFor;
    private readonly Func<string, IReadOnlyList<string>, (int Code, string Message)> _run;

    public HorizonUpdate()
        : this(tag => new HorizonInstall().FindServer(tag), HorizonSetup.ResourcesFor, HorizonConfig.Run)
    {
    }

    internal HorizonUpdate(Func<string, string?> findServer, Func<string, string> resourcesFor,
        Func<string, IReadOnlyList<string>, (int Code, string Message)> run)
    {
        _findServer = findServer;
        _resourcesFor = resourcesFor;
        _run = run;
    }

    /// <summary>
    /// Whether <paramref name="offered"/> is a build to move to from <paramref name="current"/>: another
    /// one, dated no earlier. Going to an older one is what going back is for.
    /// </summary>
    public static bool IsNewer(string offered, string current)
    {
        if (string.Equals(offered, current, StringComparison.Ordinal)) return false;
        return DateOf(offered) is not { } newer || DateOf(current) is not { } older || newer >= older;
    }

    /// <summary>"2026-12-06 (11cd443)" for a Nightly's tag, the tag itself for anything else.</summary>
    public static string Display(string tag)
    {
        var match = Tag().Match(tag);
        return match.Success ? $"{match.Groups["date"].Value} ({match.Groups["hash"].Value})" : tag;
    }

    /// <summary>Whether the build the server used before is still here to go back to.</summary>
    public bool CanGoBack(ServerConfig config) =>
        !string.IsNullOrWhiteSpace(config.PreviousModLoaderVersion)
        && config.PreviousModLoaderVersion != config.ModLoaderVersion
        && _findServer(config.PreviousModLoaderVersion) is not null
        && Directory.Exists(_resourcesFor(config.PreviousModLoaderVersion));

    /// <summary>
    /// Points the server at the build <paramref name="tag"/>, keeping the one it leaves to go back to.
    /// </summary>
    /// <returns>
    /// The build that is no longer this server's current or previous one, or null: a candidate to delete.
    /// </returns>
    /// <exception cref="UserFacingException">
    /// The build is not installed, or it cannot work with this server's settings; nothing is changed.
    /// </exception>
    public string? Switch(ServerConfig config, string tag)
    {
        var program = _findServer(tag);
        var resources = _resourcesFor(tag);
        if (program is null || !Directory.Exists(resources))
            throw new UserFacingException(Localizer.Get("Msg_HorizonBuildMissing"));

        var folder = config.FolderPath;
        var toml = HorizonConfig.PathIn(folder);
        var before = File.ReadAllBytes(toml);
        try
        {
            Require(program, ["--dir", folder, "config", "set", ResourcesKey + "=" + resources.Replace('\\', '/')]);
            // The new program has to read the settings the old one wrote before it is given the server.
            Require(program, ["--dir", folder, "config"]);
        }
        catch
        {
            File.WriteAllBytes(toml, before);
            throw;
        }

        var left = config.ModLoaderVersion;
        var dropped = config.PreviousModLoaderVersion;
        config.PreviousModLoaderVersion = left;
        config.ModLoaderVersion = tag;

        return string.IsNullOrWhiteSpace(dropped) || dropped == tag || dropped == left ? null : dropped;
    }

    private void Require(string program, IReadOnlyList<string> args)
    {
        var (code, message) = _run(program, args);
        if (code != 0)
            throw new UserFacingException(Localizer.Format("Msg_HorizonConfigRefusedFmt", message));
    }

    /// <summary>
    /// Deletes the build <paramref name="tag"/> and its game files, unless one of
    /// <paramref name="servers"/> uses it or can go back to it. Each build takes several hundred MB.
    /// </summary>
    public static void Prune(string tag, IEnumerable<ServerConfig> servers) =>
        Prune(tag, servers, AppPaths.In("horizon", "versions"), AppPaths.In("horizon", "resources"));

    internal static void Prune(string tag, IEnumerable<ServerConfig> servers, params string[] roots)
    {
        if (servers.Any(s => s.Type == ServerType.Horizon
                             && (s.ModLoaderVersion == tag || s.PreviousModLoaderVersion == tag)))
            return;

        foreach (var root in roots)
        {
            try
            {
                var folder = AtomicDownload.PathIn(root, tag);
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UserFacingException)
            {
                // Only disk space is at stake: it stays, and nothing uses it.
                Safe.Note("Horizon", "an old build could not be deleted", ex);
            }
        }
    }

    [GeneratedRegex(@"^nightly-(?<date>\d{4}-\d{2}-\d{2})-(?<hash>[0-9a-f]+)$")]
    private static partial Regex Tag();

    private static DateOnly? DateOf(string tag) =>
        DateOnly.TryParseExact(Tag().Match(tag).Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)
            ? date
            : null;
}

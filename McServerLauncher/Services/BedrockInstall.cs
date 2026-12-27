using System.Net.Http;
using System.Security.Cryptography;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Downloads a build of the Bedrock server and puts it in a server's folder.
/// </summary>
/// <remarks>
/// <para>
/// The archive is also how the server is updated, and it carries a fresh <c>server.properties</c>,
/// guest list and permissions: unpacked as it comes it would wipe the owner's. So it is unpacked
/// beside the server first, and then moved in without the files that are the owner's once they exist.
/// </para>
/// <para>
/// Mojang publishes no checksum. What stands in for it: the file must come from its own host, match
/// the MD5 the host sends with it, and on Windows the program inside must carry Microsoft's
/// signature, which is the check that would catch a build that is not theirs.
/// </para>
/// </remarks>
public class BedrockInstall
{
    /// <summary>Far above a real build, which is some 90 MB.</summary>
    private const long MaxArchiveBytes = 600L << 20;

    private const string Publisher = "Microsoft Corporation";

    /// <summary>The build is unpacked here, inside the server's folder, so that moving it in is a rename.</summary>
    private const string StagingFolder = ".bedrock-install";

    /// <summary>What belongs to the server's owner: brought by a build only when it is not there.</summary>
    private static readonly string[] Kept =
        ["server.properties", BedrockServer.GuestListFile, "permissions.json", "packetlimitconfig.json"];

    /// <summary>The same for whole folders.</summary>
    private static readonly string[] OwnersFolders = [BedrockServer.WorldsFolder, "config"];

    private const string FilesFolder = "files";

    private static readonly HttpClient SharedHttp = AppHttp.Create(TimeSpan.FromMinutes(20));

    private readonly HttpClient _http;
    private readonly Func<string, bool> _isGenuine;

    public BedrockInstall() : this(SharedHttp, IsGenuine)
    {
    }

    /// <summary>For the tests: a download that never leaves the machine, and a program nobody signed.</summary>
    internal BedrockInstall(HttpClient http, Func<string, bool> isGenuine)
    {
        _http = http;
        _isGenuine = isGenuine;
    }

    /// <summary>
    /// Puts <paramref name="release"/> into <paramref name="folder"/>, over whatever build is there: a new
    /// server, or the files of this same build again.
    /// </summary>
    /// <remarks>The server must be stopped: its program cannot be replaced while it runs.</remarks>
    public virtual async Task InstallAsync(BedrockRelease release, string folder, IProgress<string>? log,
        CancellationToken ct = default)
    {
        try
        {
            await PrepareAsync(release, folder, log, ct);
            await Task.Run(() => MoveIn(folder), ct);
        }
        finally
        {
            Discard(folder);
        }
    }

    /// <summary>
    /// Downloads <paramref name="release"/>, checks it and leaves it unpacked beside the server, which can
    /// go on running. <see cref="Update"/> puts it in place, or <see cref="Discard"/> throws it away.
    /// </summary>
    public virtual async Task PrepareAsync(BedrockRelease release, string folder, IProgress<string>? log,
        CancellationToken ct = default)
    {
        AppHttp.RequireAllowedUrl(release.Url, TrustedHosts.BedrockDownloads);
        var staging = Path.Combine(folder, StagingFolder);
        DeleteFolder(staging);
        Directory.CreateDirectory(staging);
        try
        {
            var archive = Path.Combine(staging, "bedrock-server.zip");
            await DownloadAsync(release, archive, log, ct);

            log?.Report(Localizer.Get("Msg_BedrockUnpacking"));
            await Task.Run(() => Unpack(archive, staging, ct), ct);
            File.Delete(archive);
        }
        catch
        {
            Discard(folder);
            throw;
        }
    }

    /// <summary>
    /// Puts the prepared build in place of the one there is, which is kept as <paramref name="replaced"/>.
    /// All of it or nothing: a file that cannot be replaced leaves the server as it was.
    /// </summary>
    /// <remarks>The server must be stopped.</remarks>
    internal virtual void Update(string folder, BedrockPreviousBuild replaced)
    {
        var files = Path.Combine(folder, StagingFolder, FilesFolder);
        BedrockPacks.RememberShipped(files, folder);
        BedrockPrevious.Replace(folder, files, Incoming(files, folder), replaced);
        AfterMove(folder);
    }

    /// <summary>Puts the prepared build over the same one, for files that were lost or damaged.</summary>
    /// <remarks>The server must be stopped. Nothing is kept to go back to: it is the same build.</remarks>
    internal virtual void PutAgain(string folder) => MoveIn(folder);

    /// <summary>Whether a build is prepared in <paramref name="folder"/>, waiting to be put in place.</summary>
    internal static bool IsPrepared(string folder) =>
        File.Exists(Path.Combine(folder, StagingFolder, FilesFolder, BedrockServer.ExecutableName));

    /// <summary>Throws away what <see cref="PrepareAsync"/> left.</summary>
    internal static void Discard(string folder)
    {
        try
        {
            DeleteFolder(Path.Combine(folder, StagingFolder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file an antivirus still holds. The next install clears it before it begins.
            Safe.Note("Bedrock", "the folder of an install could not be deleted", ex);
        }
    }

    private async Task DownloadAsync(BedrockRelease release, string archive, IProgress<string>? log,
        CancellationToken ct)
    {
        using var response = await _http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        AppHttp.RequireAllowedFinalUrl(response, TrustedHosts.BedrockDownloads);

        var megabytes = (response.Content.Headers.ContentLength ?? 0) / (1024.0 * 1024.0);
        log?.Report(megabytes > 0
            ? Localizer.Format("Msg_BedrockDownloadingFmt", release.Version, megabytes.ToString("0.#"))
            : Localizer.Get("Msg_BedrockDownloading"));

        var md5 = response.Content.Headers.ContentMD5 is { Length: > 0 } hash ? Convert.ToHexString(hash) : null;
        await AtomicDownload.ToFileAsync(response.Content, archive,
            verifyAsync: (part, token) =>
                DownloadVerifier.VerifyIfProvidedAsync(part, md5, HashAlgorithmName.MD5, token),
            maxBytes: MaxArchiveBytes, ct: ct);
    }

    /// <summary>Unpacks the archive beside the server, and checks the program in it.</summary>
    private void Unpack(string archive, string staging, CancellationToken ct)
    {
        var files = Path.Combine(staging, FilesFolder);
        Directory.CreateDirectory(files);
        BoundedZip.Unpack(archive, files, BadArchive, ct);

        var program = Path.Combine(files, BedrockServer.ExecutableName);
        if (!File.Exists(program)) throw BadArchive();
        if (!_isGenuine(program)) throw new UserFacingException(Localizer.Get("Msg_BedrockNotSigned"));
    }

    private static void MoveIn(string folder)
    {
        var from = Path.Combine(folder, StagingFolder, FilesFolder);
        BedrockPacks.RememberShipped(from, folder);
        foreach (var name in Incoming(from, folder))
        {
            var target = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Patiently.Do(() => File.Move(Path.Combine(from, name), target, overwrite: true));
        }
        AfterMove(folder);
    }

    /// <summary>A downloaded file is not executable on Linux until somebody says so.</summary>
    private static void AfterMove(string folder) =>
        FileModes.TryMakeExecutable(Path.Combine(folder, BedrockServer.ExecutableName));

    /// <summary>The files of a build that go into the server's folder: all but the ones that are its owner's.</summary>
    /// <remarks>
    /// The program goes last: a move cut short leaves the server with its old one, which still starts,
    /// or with none, and never with a new program among old files.
    /// </remarks>
    private static List<string> Incoming(string from, string folder) =>
        Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(from, f))
            .Where(name => !IsOwners(name) || !File.Exists(Path.Combine(folder, name)))
            .OrderBy(name => name == BedrockServer.ExecutableName)
            .ToList();

    /// <remarks><c>config/</c> says what each script pack may do, which is for the owner to edit.</remarks>
    private static bool IsOwners(string relativePath) =>
        Kept.Contains(relativePath, StringComparer.OrdinalIgnoreCase)
        || OwnersFolders.Any(owners => relativePath.StartsWith(owners + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));

    /// <summary>Only Windows can ask who signed a program; elsewhere the host and its hash are the check.</summary>
    private static bool IsGenuine(string program) =>
        !OperatingSystem.IsWindows() || PublisherSignature.IsSignedBy(program, Publisher);

    private static void DeleteFolder(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }

    private static UserFacingException BadArchive() => new(Localizer.Get("Msg_BedrockBadArchive"));
}

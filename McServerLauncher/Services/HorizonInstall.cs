using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Downloads a Horizon release and unpacks it into a folder of its own, one per build.
/// </summary>
/// <remarks>
/// <para>
/// A build is some 200 MB and is shared by every server that uses it, so it lives in the app's data
/// folder and not inside a server's. The whole archive is kept: the server program starts the game's
/// own executable, which sits beside it.
/// </para>
/// <para>
/// The folder of a build appears only when the archive arrived whole, matched the size and hash of
/// the signed list and unpacked completely. Anything short of that leaves no folder, so "it is
/// there" can be read as "it is good".
/// </para>
/// </remarks>
public class HorizonInstall
{
    private const long MaxUnpackedBytes = 2L << 30;
    private const int MaxEntries = 20_000;

    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromMinutes(20));

    /// <summary>One install at a time: two would write the same files and delete each other's.</summary>
    private static readonly SemaphoreSlim Installing = new(1, 1);

    private readonly string _root;

    public HorizonInstall() : this(AppPaths.In("horizon", "versions"))
    {
    }

    internal HorizonInstall(string root) => _root = root;

    /// <summary>What the server program is called on this system.</summary>
    public static string ServerExecutableName =>
        OperatingSystem.IsWindows() ? "horizon-server.exe" : "horizon-server";

    /// <summary>The server program of an installed build, or null when it is not installed.</summary>
    public string? FindServer(string tag)
    {
        var folder = AtomicDownload.PathIn(_root, tag);
        if (!Directory.Exists(folder)) return null;

        return Directory.EnumerateFiles(folder, ServerExecutableName, SearchOption.AllDirectories)
            .FirstOrDefault();
    }

    /// <summary>The server program of <paramref name="release"/>, downloading it first when needed.</summary>
    public async Task<string> InstallAsync(HorizonReleases.HorizonRelease release, IProgress<double>? progress,
        CancellationToken ct = default)
    {
        await Installing.WaitAsync(ct);
        try
        {
            return FindServer(release.Tag) ?? await DownloadAndUnpackAsync(release, progress, ct);
        }
        finally
        {
            Installing.Release();
        }
    }

    private async Task<string> DownloadAndUnpackAsync(HorizonReleases.HorizonRelease release,
        IProgress<double>? progress, CancellationToken ct)
    {
        AppHttp.RequireAllowedUrl(release.Url, TrustedHosts.Horizon);
        Directory.CreateDirectory(_root);
        var archive = AtomicDownload.PathIn(_root, release.FileName);
        try
        {
            using var response = await Http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            AppHttp.RequireAllowedFinalUrl(response, TrustedHosts.Horizon);

            await AtomicDownload.ToFileAsync(response.Content, archive,
                verifyAsync: (part, token) => VerifyAsync(part, release, token),
                progress: progress, maxBytes: release.Size, ct: ct);

            return Unpack(archive, release.Tag, ct);
        }
        finally
        {
            FileCleanup.TryDelete(archive);
        }
    }

    /// <summary>The size and the hash the signed list promised, or the file is refused.</summary>
    internal static async Task VerifyAsync(string path, HorizonReleases.HorizonRelease release,
        CancellationToken ct)
    {
        if (new FileInfo(path).Length != release.Size)
            throw new UserFacingException(
                Localizer.Format("Msg_ChecksumMismatchFmt", AtomicDownload.DisplayName(path)));

        await DownloadVerifier.VerifyAsync(path, release.Sha256, HashAlgorithmName.SHA256, ct);
    }

    /// <summary>Unpacks a verified archive into the build's folder, all of it or none.</summary>
    internal string Unpack(string archive, string tag, CancellationToken ct = default)
    {
        var folder = AtomicDownload.PathIn(_root, tag);
        var partial = folder + ".part";
        DeleteFolder(partial);
        Directory.CreateDirectory(partial);
        try
        {
            if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) Unzip(archive, partial, ct);
            else Untar(archive, partial, ct);

            var server = Directory.EnumerateFiles(partial, ServerExecutableName, SearchOption.AllDirectories)
                .FirstOrDefault() ?? throw BadArchive();

            // Downloaded files are not executable on Linux or macOS until somebody says so.
            foreach (var program in Directory.EnumerateFiles(Path.GetDirectoryName(server)!, "horizon-*"))
                FileModes.TryMakeExecutable(program);

            DeleteFolder(folder);
            Directory.Move(partial, folder);
            return Path.Combine(folder, Path.GetRelativePath(partial, server));
        }
        finally
        {
            DeleteFolder(partial);
        }
    }

    private static void Unzip(string archive, string destination, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.Count > MaxEntries) throw BadArchive();

        long total = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            total += entry.Length;
            if (total > MaxUnpackedBytes) throw BadArchive();

            var target = Inside(destination, entry.FullName);
            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static void Untar(string archive, string destination, CancellationToken ct)
    {
        using var file = File.OpenRead(archive);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var tar = new TarReader(gzip);

        long total = 0;
        var entries = 0;
        while (tar.GetNextEntry() is { } entry)
        {
            ct.ThrowIfCancellationRequested();
            total += entry.Length;
            if (++entries > MaxEntries || total > MaxUnpackedBytes) throw BadArchive();

            var target = Inside(destination, entry.Name);
            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    Directory.CreateDirectory(target);
                    break;
                case TarEntryType.RegularFile or TarEntryType.V7RegularFile:
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                    break;
                default:
                    // A link can point anywhere, and the build has no need of one.
                    throw BadArchive();
            }
        }
    }

    /// <summary>Where an entry lands, which must be inside <paramref name="folder"/>.</summary>
    private static string Inside(string folder, string entryName)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(root, entryName));
        return target.StartsWith(root, StringComparison.Ordinal) ? target : throw BadArchive();
    }

    private static void DeleteFolder(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }

    private static UserFacingException BadArchive() => new(Localizer.Get("Msg_HorizonBadArchive"));
}

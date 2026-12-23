using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// The Forge and NeoForge installs end to end without the network: what is asked for, what is refused
/// before anything runs, and what is read back afterwards. The "Java" is a script that writes what a
/// real installer would, so the detection of the result is exercised too.
/// </summary>
public class LoaderInstallerDownloadTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mcsl-loader-").FullName;
    private readonly string _folder;
    private readonly List<string> _log = [];
    private readonly List<string> _asked = [];
    private readonly Dictionary<string, byte[]> _served = [];

    public LoaderInstallerDownloadTests() => _folder = Directory.CreateDirectory(Path.Combine(_root, "server")).FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private const string ForgeUrl =
        "https://maven.minecraftforge.net/net/minecraftforge/forge/1.20.1-47.3.0/forge-1.20.1-47.3.0-installer.jar";

    private const string NeoUrl =
        "https://maven.neoforged.net/releases/net/neoforged/neoforge/21.1.5/neoforge-21.1.5-installer.jar";

    private sealed class Handler(Dictionary<string, byte[]> served, List<string> asked) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            asked.Add(url);
            return Task.FromResult(served.TryGetValue(url, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(bytes), RequestMessage = request }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
        }
    }

    private sealed class Sink(List<string> into) : IProgress<string>
    {
        public void Report(string value) { lock (into) into.Add(value); }
    }

    private ModLoaderService Service() => new(new HttpClient(new Handler(_served, _asked)));

    private static byte[] Jar(string entry)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry(entry).Open()))
            writer.Write("{}");
        return stream.ToArray();
    }

    private void Serve(string url, byte[] installer, string extension, HashAlgorithmName algorithm,
        string? hash = null)
    {
        _served[url] = installer;
        var digest = algorithm == HashAlgorithmName.SHA1 ? SHA1.HashData(installer) : SHA256.HashData(installer);
        _served[url + extension] = Encoding.ASCII.GetBytes(hash ?? Convert.ToHexString(digest).ToLowerInvariant());
    }

    /// <summary>A stand-in for java that writes <paramref name="creates"/> where it is run.</summary>
    private string Java(params string[] creates)
    {
        var windows = OperatingSystem.IsWindows();
        var path = Path.Combine(_root, windows ? "java.cmd" : "java.sh");
        var script = new StringBuilder(windows ? "@echo off\r\n" : "#!/bin/sh\n");
        foreach (var file in creates)
        {
            var parts = file.Split('/');
            var folder = string.Join(windows ? '\\' : '/', parts[..^1]);
            var name = string.Join(windows ? '\\' : '/', parts);
            if (folder.Length > 0)
                script.Append(windows ? $"mkdir \"{folder}\"\r\n" : $"mkdir -p \"{folder}\"\n");
            script.Append(windows ? $"echo x> \"{name}\"\r\n" : $"echo x > \"{name}\"\n");
        }
        File.WriteAllText(path, script.ToString());
        if (!windows)
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static string ArgsName => OperatingSystem.IsWindows() ? "win_args.txt" : "unix_args.txt";

    private Task<ModLoaderService.ForgeInstallResult> Forge(string java) =>
        Service().InstallForgeServerAsync(_folder, "1.20.1", "47.3.0", java, new Sink(_log));

    private Task<ModLoaderService.ForgeInstallResult> Neo(string java) =>
        Service().InstallNeoForgeServerAsync(_folder, "21.1.5", java, new Sink(_log));

    private string[] Steps(params string[] expected)
    {
        lock (_log) return _log.Where(expected.Contains).ToArray();
    }

    private void NothingIsLeftBut(params string[] expected) =>
        Assert.Equal(expected, Directory.EnumerateFileSystemEntries(_folder).Select(Path.GetFileName).Order());

    [Fact]
    public async Task ForgeIsVerifiedWithSha1AndReportsItsArgsFile()
    {
        Serve(ForgeUrl, Jar("install_profile.json"), ".sha1", HashAlgorithmName.SHA1);

        var result = await Forge(Java($"libraries/net/minecraftforge/forge/1.20.1-47.3.0/{ArgsName}"));

        Assert.Equal(new ModLoaderService.ForgeInstallResult(null, "1.20.1-47.3.0"), result);
        Assert.Equal([ForgeUrl, ForgeUrl + ".sha1"], _asked);
        string[] steps =
        [
            Localizer.Format("Msg_ForgeDownloadingInstaller", "47.3.0"), Localizer.Get("Msg_VerifyingChecksum"),
            Localizer.Get("Msg_VerifyingJarStructure"), Localizer.Get("Msg_ForgeRunningInstaller"),
        ];
        Assert.Equal(steps, Steps(steps));
        NothingIsLeftBut("libraries");
    }

    [Fact]
    public async Task AnOldForgeReportsTheJarItLeft()
    {
        Serve(ForgeUrl, Jar("install_profile.json"), ".sha1", HashAlgorithmName.SHA1);

        var result = await Forge(Java("forge-1.20.1-47.3.0.jar"));

        Assert.Equal(new ModLoaderService.ForgeInstallResult("forge-1.20.1-47.3.0.jar", null), result);
    }

    [Fact]
    public async Task NeoForgeIsVerifiedWithSha256AndReportsItsArgsFile()
    {
        Serve(NeoUrl, Jar("install_profile.json"), ".sha256", HashAlgorithmName.SHA256);

        var result = await Neo(Java($"libraries/net/neoforged/neoforge/21.1.5/{ArgsName}"));

        Assert.Equal(new ModLoaderService.ForgeInstallResult(null, "21.1.5"), result);
        Assert.Equal([NeoUrl, NeoUrl + ".sha256"], _asked);
        string[] steps =
        [
            Localizer.Format("Msg_NeoForgeDownloadingInstaller", "21.1.5"), Localizer.Get("Msg_VerifyingChecksum"),
            Localizer.Get("Msg_VerifyingJarStructure"), Localizer.Get("Msg_NeoForgeRunningInstaller"),
        ];
        Assert.Equal(steps, Steps(steps));
        NothingIsLeftBut("libraries");
    }

    [Fact]
    public async Task ANeoForgeThatLeavesNoArgsFileReportsNothingToLaunch()
    {
        Serve(NeoUrl, Jar("install_profile.json"), ".sha256", HashAlgorithmName.SHA256);

        var result = await Neo(Java());

        Assert.Equal(new ModLoaderService.ForgeInstallResult(null, null), result);
    }

    [Fact]
    public async Task AnInstallerWithNoChecksumIsNeverRun()
    {
        _served[ForgeUrl] = Jar("install_profile.json");
        _served[NeoUrl] = Jar("install_profile.json");
        var java = Java("ran.txt");

        var forge = await Assert.ThrowsAsync<UserFacingException>(() => Forge(java));
        var neo = await Assert.ThrowsAsync<UserFacingException>(() => Neo(java));

        Assert.Equal(Localizer.Get("Msg_ForgeNoChecksum"), forge.Message);
        Assert.Equal(Localizer.Get("Msg_NeoForgeNoChecksum"), neo.Message);
        NothingIsLeftBut();
    }

    [Fact]
    public async Task AnInstallerThatDoesNotMatchItsChecksumIsNeverRun()
    {
        Serve(ForgeUrl, Jar("install_profile.json"), ".sha1", HashAlgorithmName.SHA1, hash: new string('0', 40));
        Serve(NeoUrl, Jar("install_profile.json"), ".sha256", HashAlgorithmName.SHA256, hash: new string('0', 64));
        var java = Java("ran.txt");

        await Assert.ThrowsAnyAsync<Exception>(() => Forge(java));
        await Assert.ThrowsAnyAsync<Exception>(() => Neo(java));

        NothingIsLeftBut();
    }

    [Fact]
    public async Task AJarThatIsNotAnInstallerIsNeverRun()
    {
        Serve(ForgeUrl, Jar("something-else.json"), ".sha1", HashAlgorithmName.SHA1);
        Serve(NeoUrl, Jar("something-else.json"), ".sha256", HashAlgorithmName.SHA256);
        var java = Java("ran.txt");

        var forge = await Assert.ThrowsAsync<UserFacingException>(() => Forge(java));
        var neo = await Assert.ThrowsAsync<UserFacingException>(() => Neo(java));

        Assert.Equal(Localizer.Get("Msg_ForgeInstallerInvalid"), forge.Message);
        Assert.Equal(Localizer.Get("Msg_ForgeInstallerInvalid"), neo.Message);
        NothingIsLeftBut();
    }

    [Fact]
    public async Task AFailingInstallerIsReportedAndCleanedUp()
    {
        Serve(NeoUrl, Jar("install_profile.json"), ".sha256", HashAlgorithmName.SHA256);
        var java = Path.Combine(_root, OperatingSystem.IsWindows() ? "fail.cmd" : "fail.sh");
        File.WriteAllText(java, OperatingSystem.IsWindows() ? "@exit /b 3\r\n" : "#!/bin/sh\nexit 3\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(java, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var error = await Assert.ThrowsAsync<UserFacingException>(() => Neo(java));

        Assert.Equal(Localizer.Format("Msg_ForgeInstallerFailed", 3), error.Message);
        NothingIsLeftBut();
    }
}

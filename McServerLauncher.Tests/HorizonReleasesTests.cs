using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using McServerLauncher.Services;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace McServerLauncher.Tests;

/// <summary>
/// Trusting Horizon's release list and installing what it names. No test here touches the network.
/// </summary>
public sealed class HorizonReleasesTests : IDisposable
{
    private const string Windows = "horizon-windows-x64.zip";

    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-horizon-").FullName;
    private readonly Ed25519PrivateKeyParameters _key = new(new SecureRandom());

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string RecordPath => Path.Combine(_folder, "list.json");

    private HorizonReleases Reader() => new(_key.GeneratePublicKey().GetEncoded(), RecordPath);

    private string Sign(object list)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(list);
        byte[] message = [.. Encoding.ASCII.GetBytes(HorizonReleases.SignedPrefix), .. payload];
        var signer = new Ed25519Signer();
        signer.Init(true, _key);
        signer.BlockUpdate(message, 0, message.Length);
        return JsonSerializer.Serialize(new
        {
            payload = Convert.ToBase64String(payload),
            signatures = new[] { Convert.ToBase64String(signer.GenerateSignature()) }
        });
    }

    private static object Tag(string tag, string file = Windows, long size = 10) =>
        new { tag, files = new[] { new { name = file, sha256 = new string('a', 64), size } } };

    private static object List(long seq, params object[] tags) => ListOn("https://dl.playhorizon.dev/{tag}/{file}", seq, tags);

    private static object ListOn(string baseUrl, long seq, params object[] tags) =>
        new { format = 2, role = "releases", epoch = 1, seq, bases = new[] { baseUrl }, tags };

    [Fact]
    public void TheRealListPassesWithTheProjectsKey()
    {
        var envelope = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "horizon-releases.json"));
        var reader = new HorizonReleases(Convert.FromBase64String(HorizonReleases.ReleaseKey), RecordPath);

        var release = reader.Accept(envelope, Windows);

        Assert.Equal("nightly-2026-12-06-11cd443", release.Tag);
        Assert.Equal("1a0dd54a0746cdd0a5495f98ce4a5249e8b25e6e3fe67228a18b2ea8ae8cbde8", release.Sha256);
        Assert.Equal(84028751, release.Size);
        Assert.Equal("https://dl.playhorizon.dev/nightly-2026-12-06-11cd443/horizon-windows-x64.zip", release.Url);
    }

    [Fact]
    public void AListSignedByAnotherKeyIsRefused()
    {
        var envelope = Sign(List(1, Tag("nightly-2026-12-06-11cd443")));
        var other = new Ed25519PrivateKeyParameters(new SecureRandom()).GeneratePublicKey().GetEncoded();

        Assert.Throws<UserFacingException>(() => new HorizonReleases(other, RecordPath).Accept(envelope, Windows));
        Assert.False(File.Exists(RecordPath));
    }

    [Fact]
    public void AChangedPayloadIsRefused()
    {
        var signed = JsonDocument.Parse(Sign(List(1, Tag("nightly-2026-12-06-11cd443")))).RootElement;
        var forged = JsonDocument.Parse(Sign(List(2, Tag("nightly-2026-12-07-abcdef0")))).RootElement;
        var mixed = JsonSerializer.Serialize(new
        {
            payload = forged.GetProperty("payload").GetString(),
            signatures = new[] { signed.GetProperty("signatures")[0].GetString() }
        });

        Assert.Throws<UserFacingException>(() => Reader().Accept(mixed, Windows));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"payload\":\"%%\",\"signatures\":[]}")]
    [InlineData("{\"payload\":\"e30=\",\"signatures\":[]}")]
    public void RubbishIsRefusedAsAMessageForTheUser(string envelope)
    {
        Assert.Throws<UserFacingException>(() => Reader().Accept(envelope, Windows));
    }

    [Fact]
    public void AnOlderListIsRefusedAndTheSameOneIsNot()
    {
        var newer = Sign(List(5, Tag("nightly-2026-12-06-11cd443")));
        var older = Sign(List(4, Tag("nightly-2026-12-03-8c40222")));
        var reader = Reader();

        reader.Accept(newer, Windows);
        reader.Accept(newer, Windows);

        Assert.Throws<UserFacingException>(() => reader.Accept(older, Windows));
    }

    [Fact]
    public void TheNewestNightlyWithAFileForTheSystemIsChosen()
    {
        var envelope = Sign(List(1,
            Tag("sdk-11cd4438f756aa5ed1fb90802dfde0cf7a9e38be"),
            Tag("nightly-2026-12-03-8c40222"),
            Tag("nightly-2026-12-06-11cd443"),
            Tag("nightly-2026-12-07-abcdef0", "horizon-server-linux-x86_64.tar.gz")));

        Assert.Equal("nightly-2026-12-06-11cd443", Reader().Accept(envelope, Windows).Tag);
    }

    [Theory]
    [InlineData("nightly-2026-12-06-11cd443/../..")]
    [InlineData("nightly")]
    [InlineData("v1.0.0")]
    public void ATagThatIsNotADatedNightlyIsIgnored(string tag)
    {
        Assert.Throws<UserFacingException>(() => Reader().Accept(Sign(List(1, Tag(tag))), Windows));
    }

    [Fact]
    public void ABuildOnAnotherHostIsRefused()
    {
        var envelope = Sign(ListOn("https://example.com/{tag}/{file}", 1, Tag("nightly-2026-12-06-11cd443")));

        Assert.Throws<UserFacingException>(() => Reader().Accept(envelope, Windows));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(HorizonReleases.MaxArchiveBytes + 1)]
    public void AnImpossibleSizeIsRefused(long size)
    {
        var envelope = Sign(List(1, Tag("nightly-2026-12-06-11cd443", size: size)));

        Assert.Throws<UserFacingException>(() => Reader().Accept(envelope, Windows));
    }

    [Theory]
    [InlineData(HorizonReleases.Os.Windows, Architecture.X64, Windows)]
    [InlineData(HorizonReleases.Os.Windows, Architecture.Arm64, "horizon-windows-arm64.zip," + Windows)]
    [InlineData(HorizonReleases.Os.Linux, Architecture.X64,
        "horizon-server-linux-x86_64.tar.gz,horizon-linux-x86_64.tar.gz")]
    [InlineData(HorizonReleases.Os.MacOs, Architecture.Arm64, "horizon-macos-arm64.zip")]
    [InlineData(HorizonReleases.Os.MacOs, Architecture.X64, "horizon-macos-x64.zip")]
    [InlineData(HorizonReleases.Os.Linux, Architecture.Arm64, "")]
    [InlineData(HorizonReleases.Os.Windows, Architecture.X86, "")]
    public void EachSystemGetsItsArchives(HorizonReleases.Os os, Architecture arch, string expected)
    {
        Assert.Equal(expected, string.Join(',', HorizonReleases.AssetNamesFor(os, arch)));
    }

    [Fact]
    public void WindowsOnArmTakesTheX64BuildWhenThereIsNoArmOne()
    {
        var envelope = Sign(List(1, Tag("nightly-2026-12-06-11cd443")));

        var release = Reader().Accept(envelope, "horizon-windows-arm64.zip", Windows);

        Assert.Equal(Windows, release.FileName);
    }

    [Fact]
    public async Task AFileOfTheWrongSizeOrHashIsRefused()
    {
        var path = Path.Combine(_folder, "a.zip");
        await File.WriteAllTextAsync(path, "hello");
        var hash = Convert.ToHexString(SHA256.HashData("hello"u8.ToArray()));
        var good = new HorizonReleases.HorizonRelease("t", "a.zip", "u", hash, 5);

        await HorizonInstall.VerifyAsync(path, good, CancellationToken.None);
        await Assert.ThrowsAsync<UserFacingException>(
            () => HorizonInstall.VerifyAsync(path, good with { Size = 6 }, CancellationToken.None));
        await Assert.ThrowsAsync<UserFacingException>(
            () => HorizonInstall.VerifyAsync(path, good with { Sha256 = new string('0', 64) }, CancellationToken.None));
    }

    private string Zip(params string[] entries)
    {
        var path = Path.Combine(_folder, Guid.NewGuid() + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var name in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write("x");
        }
        return path;
    }

    [Fact]
    public void AnArchiveUnpacksIntoItsOwnFolder()
    {
        var install = new HorizonInstall(Path.Combine(_folder, "versions"));
        var archive = Zip("horizon/" + HorizonInstall.ServerExecutableName, "horizon/LICENSE");

        var server = install.Unpack(archive, "nightly-2026-12-06-11cd443");

        Assert.True(File.Exists(server));
        Assert.Equal(server, install.FindServer("nightly-2026-12-06-11cd443"));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("horizon/../../outside.txt")]
    public void AnEntryThatLeavesTheFolderLeavesNoBuild(string entry)
    {
        var versions = Path.Combine(_folder, "versions");
        var install = new HorizonInstall(versions);
        var archive = Zip("horizon/" + HorizonInstall.ServerExecutableName, entry);

        Assert.Throws<UserFacingException>(() => install.Unpack(archive, "nightly-2026-12-06-11cd443"));

        Assert.Null(install.FindServer("nightly-2026-12-06-11cd443"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(versions));
        Assert.False(File.Exists(Path.Combine(versions, "outside.txt")));
    }

    [Fact]
    public void AnArchiveWithoutTheServerIsRefused()
    {
        var install = new HorizonInstall(Path.Combine(_folder, "versions"));

        Assert.Throws<UserFacingException>(() => install.Unpack(Zip("readme.txt"), "nightly-2026-12-06-11cd443"));
        Assert.Null(install.FindServer("nightly-2026-12-06-11cd443"));
    }

    private string Tar(params TarEntry[] entries)
    {
        var path = Path.Combine(_folder, Guid.NewGuid() + ".tar.gz");
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionMode.Compress);
        using var tar = new TarWriter(gzip);
        foreach (var entry in entries) tar.WriteEntry(entry);
        return path;
    }

    private static PaxTarEntry TarFile(string name) =>
        new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream("x"u8.ToArray()) };

    [Fact]
    public void ATarUnpacksItsFoldersAndFiles()
    {
        var install = new HorizonInstall(Path.Combine(_folder, "versions"));
        var archive = Tar(new PaxTarEntry(TarEntryType.Directory, "horizon/"),
            TarFile("horizon/" + HorizonInstall.ServerExecutableName), TarFile("horizon/LICENSE"));

        var server = install.Unpack(archive, "nightly-2026-12-06-11cd443");

        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(server)!, "LICENSE")));
    }

    [Fact]
    public void ATarWithALinkOrAnEscapingEntryLeavesNoBuild()
    {
        var versions = Path.Combine(_folder, "versions");
        var install = new HorizonInstall(versions);
        var link = new PaxTarEntry(TarEntryType.SymbolicLink, "horizon/link") { LinkName = "/etc" };

        foreach (var bad in new TarEntry[] { link, TarFile("../outside.txt") })
        {
            var archive = Tar(TarFile("horizon/" + HorizonInstall.ServerExecutableName), bad);

            Assert.Throws<UserFacingException>(() => install.Unpack(archive, "nightly-2026-12-06-11cd443"));
            Assert.Empty(Directory.EnumerateFileSystemEntries(versions));
        }
    }
}

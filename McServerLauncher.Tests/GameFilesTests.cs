using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// The way from a game version to its pictures and names: Mojang's description, the jar, what is kept
/// of it and the file of the language.
/// </summary>
/// <remarks>Mojang here is a handler that answers from memory; the version is one that does not exist, so
/// that no launcher on the computer has it.</remarks>
public sealed class GameFilesTests : IDisposable
{
    private const string Version = "0.0.0-test";
    private const string VersionUrl = "https://piston-meta.mojang.com/v1/packages/0/0.json";
    private const string IndexUrl = "https://piston-meta.mojang.com/v1/packages/1/1.json";
    private const string JarUrl = "https://piston-data.mojang.com/v1/objects/2/client.jar";

    private static readonly byte[] Spanish = Encoding.UTF8.GetBytes("""{"item.minecraft.diamond":"Diamante"}""");

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mcl-gamefiles-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, byte[]> _served = [];
    private readonly List<string> _asked = [];

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temp */ }
    }

    private sealed class Mojang(Dictionary<string, byte[]> served, List<string> asked) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            asked.Add(url);
            return Task.FromResult(served.TryGetValue(url, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes), RequestMessage = request }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
        }
    }

    private static string Sha1(byte[] bytes) => Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant();

    private static byte[] Jar()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in new[] { "net/minecraft/Main.class", "assets/minecraft/textures/item/diamond.png" })
                zip.CreateEntry(name).Open().Dispose();
        return stream.ToArray();
    }

    private void Serve(string? jarHash = null, string jarUrl = JarUrl)
    {
        var jar = Jar();
        var hash = Sha1(Spanish);
        _served[jarUrl] = jar;
        _served[$"https://resources.download.minecraft.net/{hash[..2]}/{hash}"] = Spanish;
        _served[IndexUrl] = Encoding.UTF8.GetBytes(
            $$$"""{"objects":{"minecraft/lang/es_es.json":{"hash":"{{{hash}}}","size":1} } }""");
        _served[VersionUrl] = Encoding.UTF8.GetBytes($$$"""
            {"assetIndex":{"id":"1","url":"{{{IndexUrl}}}","sha1":"0","size":1},"libraries":[],
             "downloads":{"client":{"url":"{{{jarUrl}}}","sha1":"{{{jarHash ?? Sha1(jar)}}}","size":1} } }
            """);
    }

    private Task<GameFilePaths> Fetch(string language = "es_es") => GameFiles.FetchAsync(
        new HttpClient(new Mojang(_served, _asked)), _ => Task.FromResult<string?>(VersionUrl), _folder, Version, language);

    [Fact]
    public async Task WhatIsLookedAtIsKeptAndTheRestOfTheJarIsNot()
    {
        Serve();
        var files = await Fetch();

        using (var pack = ZipFile.OpenRead(files.Pack))
            Assert.Equal("assets/minecraft/textures/item/diamond.png", Assert.Single(pack.Entries).FullName);
        Assert.Equal(Spanish, File.ReadAllBytes(files.Language!));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);   // the jar is not left behind
    }

    [Fact]
    public async Task TheSecondTimeNothingIsDownloaded()
    {
        Serve();
        await Fetch();
        _asked.Clear();
        await Fetch();

        Assert.Empty(_asked);
    }

    [Fact]
    public async Task AnotherLanguageDoesNotDownloadTheJarAgain()
    {
        Serve();
        await Fetch("en_us");
        _asked.Clear();
        await Fetch();

        Assert.DoesNotContain(JarUrl, _asked);
    }

    [Fact]
    public async Task ALanguageTheGameDoesNotHaveLeavesTheEnglishNames()
    {
        Serve();
        var files = await Fetch("xx_xx");

        Assert.Null(files.Language);
        Assert.True(File.Exists(files.Pack));
    }

    [Fact]
    public async Task AJarThatIsNotTheOneAnnouncedIsNotUsed()
    {
        Serve(jarHash: new string('0', 40));

        await Assert.ThrowsAnyAsync<Exception>(() => Fetch());
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task AJarFromAnotherHostIsNotAskedFor()
    {
        const string elsewhere = "https://example.org/client.jar";
        Serve(jarUrl: elsewhere);

        await Assert.ThrowsAnyAsync<Exception>(() => Fetch());
        Assert.DoesNotContain(elsewhere, _asked);
    }
}

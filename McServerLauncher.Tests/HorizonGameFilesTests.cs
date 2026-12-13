using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>The game files Horizon needs when the official launcher does not have them.</summary>
public sealed class HorizonGameFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hz-game").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>SHA-1 of the text "client".</summary>
    private const string ClientSha1 = "d2a04d71301a8915217dd5faf81d12cffd6cd958";

    private static string Json(string libraryPath = "a/b.jar", string rules = "") => $$"""
        { "assetIndex": { "id": "34", "url": "https://piston-meta.mojang.com/i", "sha1": "1111", "size": 1 },
          "downloads": { "client": { "url": "https://piston-data.mojang.com/c", "sha1": "{{ClientSha1}}", "size": 6 } },
          "libraries": [ { {{rules}} "downloads": { "artifact":
              { "path": "{{libraryPath}}", "url": "https://libraries.minecraft.net/x", "sha1": "2222", "size": 3 } } } ] }
        """;

    private static int Libraries(string rules, string os = "windows", string arch = "x86_64") =>
        HorizonGameFiles.Read(Json(rules: rules), os, arch).Libraries.Count;

    [Fact]
    public void TheClientTheIndexAndTheLibrariesAreWhatIsWanted()
    {
        var wanted = HorizonGameFiles.Read(Json(), "windows", "x86_64");

        Assert.Equal(["client.jar", "assets/indexes/34.json", "libraries/a/b.jar"], wanted.All.Select(f => f.Path));
    }

    [Fact]
    public void OnlyThisSystemsLibrariesAreTaken()
    {
        const string windows = "\"rules\": [ { \"action\": \"allow\", \"os\": { \"name\": \"windows\" } } ],";
        const string notMac = "\"rules\": [ { \"action\": \"allow\" }, { \"action\": \"disallow\", \"os\": { \"name\": \"osx\" } } ],";
        const string x86 = "\"rules\": [ { \"action\": \"allow\", \"os\": { \"name\": \"windows\", \"arch\": \"x86\" } } ],";

        Assert.Equal(1, Libraries(windows));
        Assert.Equal(0, Libraries(windows, "linux"));
        Assert.Equal(1, Libraries(notMac, "linux"));
        Assert.Equal(0, Libraries(notMac, "osx"));
        Assert.Equal(0, Libraries(x86));
        Assert.Equal(1, Libraries(x86, arch: "x86"));
    }

    [Theory]
    [InlineData("../outside.jar")]
    [InlineData("a//b.jar")]
    [InlineData("C:/b.jar")]
    public void APathThatWouldLeaveTheCacheIsRefused(string path) =>
        Assert.Throws<UserFacingException>(() => HorizonGameFiles.Read(Json(path), "windows", "x86_64"));

    [Fact]
    public async Task TheLaunchersCopyCountsOnlyWhenItIsCompleteAndTheSameClient()
    {
        var wanted = HorizonGameFiles.Read(Json(), "windows", "x86_64");
        void Put(string path, string text)
        {
            var full = Path.Combine(_dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        Task<bool> Has() => HorizonGameFiles.LauncherHasAsync(wanted, _dir, "26.3");

        Put("versions/26.3/26.3.jar", "client");
        Put("assets/indexes/34.json", "{}");
        Assert.False(await Has());
        Put("libraries/a/b.jar", "lib");
        Assert.True(await Has());
        Put("versions/26.3/26.3.jar", "another");
        Assert.False(await Has());
    }

    [Fact]
    public async Task OnlyWhatIsNotAlreadyThereIsDownloaded()
    {
        var wanted = HorizonGameFiles.Read(Json(), "windows", "x86_64");
        File.WriteAllText(Path.Combine(_dir, "client.jar"), "client");
        var fetched = new List<string>();

        await HorizonGameFiles.DownloadAsync(wanted, _dir, (file, path) =>
        {
            fetched.Add(file.Path);
            Assert.True(Directory.Exists(Path.GetDirectoryName(path)));
            return Task.CompletedTask;
        }, progress: null);

        Assert.Equal(["assets/indexes/34.json", "libraries/a/b.jar"], fetched);
    }
}

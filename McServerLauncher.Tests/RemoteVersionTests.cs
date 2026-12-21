using System.Text.Json;
using McServerLauncher.Models;
using McServerLauncher.Models.Store;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Version names from other servers never reach a path, a URL or a query as written.</summary>
public class RemoteVersionTests
{
    [Theory]
    [InlineData("1.21.1")]
    [InlineData("47.4.0")]
    [InlineData("21.1.77-beta")]
    [InlineData("10.13.4.1614-1.7.10")]
    [InlineData("0.16.14+build.3")]
    [InlineData("24w14a")]
    [InlineData("1.14 Pre-Release 5")]
    public void RealVersionNamesAreAccepted(string version) => Assert.True(RemoteVersion.IsSafe(version));

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("1.0/../../evil")]
    [InlineData("1.0\\evil")]
    [InlineData("1.0?x=1")]
    [InlineData("1.0#a")]
    [InlineData("1.0%2e%2e")]
    [InlineData("1.0\"]")]
    public void AnythingElseIsRefused(string version)
    {
        Assert.False(RemoteVersion.IsSafe(version));
        Assert.Throws<UserFacingException>(() => RemoteVersion.Require(version));
    }

    [Fact]
    public async Task ALoaderVersionThatIsNotOneDownloadsNothing()
    {
        var folder = Directory.CreateTempSubdirectory("mcsl-ver-").FullName;
        try
        {
            var loaders = new ModLoaderService();
            await Assert.ThrowsAsync<UserFacingException>(() =>
                loaders.InstallForgeServerAsync(folder, "1.21.1", "../../evil", "java", null));
            await Assert.ThrowsAsync<UserFacingException>(() =>
                loaders.InstallNeoForgeServerAsync(folder, "21.1/../x", "java", null));
            await Assert.ThrowsAsync<UserFacingException>(() =>
                loaders.DownloadFabricServerAsync("1.21.1", "0.16?x", Path.Combine(folder, "a.jar"), null));
            Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void AGameVersionCannotEndTheSearchFilterEarly()
    {
        var hostile = "1.21\"],[\"project_type:modpack";
        var groups = ModrinthService.FacetGroups(ServerType.Fabric, hostile, StoreSideFilter.All);

        using var facets = JsonDocument.Parse("[" + string.Join(",", groups) + "]");
        var values = facets.RootElement.EnumerateArray().SelectMany(g => g.EnumerateArray())
            .Select(v => v.GetString()).ToList();

        Assert.Contains("versions:" + hostile, values);
        Assert.DoesNotContain("project_type:modpack", values);
    }
}

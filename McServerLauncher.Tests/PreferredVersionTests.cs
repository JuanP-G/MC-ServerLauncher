using McServerLauncher.Models.Modrinth;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Which of a project's versions "install" means.</summary>
public class PreferredVersionTests
{
    private static VersionResult V(string number, string? type) => new() { VersionNumber = number, VersionType = type };

    [Theory]
    [InlineData("release:1,alpha:2", "1")]
    [InlineData("alpha:3,beta:2,release:1", "1")]
    [InlineData("alpha:3,beta:2,beta:1", "2")]
    [InlineData("alpha:2,alpha:1", "2")]
    [InlineData("-:3,release:2", "3")]
    public void TheNewestReleaseComesBeforeANewerBetaOrAlpha(string listed, string expected)
    {
        var versions = listed.Split(',').Select(v => v.Split(':'))
            .Select(p => V(p[1], p[0] == "-" ? null : p[0])).ToList();

        Assert.Equal(expected, ModrinthService.Preferred(versions)!.VersionNumber);
    }

    [Fact]
    public void NoVersionsIsNoVersion() => Assert.Null(ModrinthService.Preferred(new List<VersionResult>()));
}

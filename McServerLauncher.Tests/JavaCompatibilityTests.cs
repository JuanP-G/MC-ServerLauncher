using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Which installed Java a server may run on, and which one to download when none fits.
/// </summary>
/// <remarks>
/// Minecraft 1.17 and 1.17.1 declare Java 16, and Adoptium publishes no Java 16 at all (checked
/// against its API: <c>/v3/assets/latest/16/hotspot</c> answers <c>[]</c>). With 16 only accepting
/// 16, a 1.17 server could neither use a Java 17 already installed nor download a 16, and failed to
/// start with "No Java 16 download was found".
/// </remarks>
public class JavaCompatibilityTests
{
    [Fact]
    public void ThePickedJavaIsTheClosestNotTheFirstFound()
    {
        var installed = new[]
        {
            new JavaService.JavaInstall("a", 25), new JavaService.JavaInstall("b", 21),
            new JavaService.JavaInstall("c", 17), new JavaService.JavaInstall("d", 8),
        };

        Assert.Equal("b", JavaService.PickClosest(installed, 21)!.Path);   // exact, though 25 came first
        Assert.Equal("a", JavaService.PickClosest(installed, 22)!.Path);   // nothing between
        Assert.Equal("c", JavaService.PickClosest(installed, 17)!.Path);
        Assert.Equal("d", JavaService.PickClosest(installed, 8)!.Path);    // 8 is only ever exact
        Assert.Null(JavaService.PickClosest(installed, 26));
    }

    [Fact]
    public void ABareJavaIsFoundOnThePath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mcl-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var name = OperatingSystem.IsWindows() ? "java.exe" : "java";
            File.WriteAllText(Path.Combine(dir, name), "");
            var path = "/nowhere" + Path.PathSeparator + dir;

            Assert.Equal(Path.Combine(dir, name), JavaService.OnPath("java", path));
            Assert.Null(JavaService.OnPath("javac", path));
            Assert.Null(JavaService.OnPath("java", null));
            Assert.Null(JavaService.OnPath(Path.Combine(dir, name), path));   // a path is not looked up
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData(8, 8, true)]
    [InlineData(17, 8, false)]     // old servers want exactly 8
    [InlineData(16, 16, true)]
    [InlineData(17, 16, true)]     // the fix: 1.17.x runs on 17
    [InlineData(21, 16, false)]    // nothing promises 1.17 runs on anything later
    [InlineData(21, 17, true)]
    [InlineData(17, 21, false)]
    public void WhichInstalledJavaFits(int installed, int required, bool fits) =>
        Assert.Equal(fits, JavaService.IsCompatible(installed, required));

    [Theory]
    [InlineData(8, 8)]
    [InlineData(16, 17)]
    [InlineData(17, 17)]
    [InlineData(21, 21)]
    public void WhatGetsDownloaded(int required, int downloaded) =>
        Assert.Equal(downloaded, JavaService.DownloadableMajor(required));

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(21)]
    [InlineData(25)]
    public void WhatGetsDownloadedAlwaysFits(int required) =>
        Assert.True(JavaService.IsCompatible(JavaService.DownloadableMajor(required), required));
}

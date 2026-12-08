using McServerLauncher.Services;
using Xunit;

namespace McServerLauncher.Tests;

/// <summary>Non-Latin names in the files the app reads and writes beside the server (issue #245).</summary>
public sealed class NonLatinFilesTests : IDisposable
{
    private const string Russian = "\u041c\u0438\u0440";
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-nonlatin-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* best-effort */ }
    }

    [Theory]
    [InlineData(@"\u041C\u0438\u0440")]   // as java.util.Properties escapes it
    [InlineData(Russian)]                 // as plain UTF-8
    public void TheLevelNameIsReadAsTheServerReadsIt(string stored)
    {
        var path = Path.Combine(_folder, "server.properties");
        File.WriteAllText(path, "level-name=" + stored + "\n");

        var props = new ServerPropertiesService().Read(path);

        Assert.Equal(Russian, ServerPropertiesService.GetLevelName(props));
    }

    [Fact]
    public void ANewServersMotdIsWrittenInAscii()
    {
        new ServerCreationService().WriteInitialProperties(_folder, 25565, Russian);

        var text = File.ReadAllText(Path.Combine(_folder, "server.properties"));

        Assert.Contains(@"motd=\u041c\u0438\u0440", text);
        Assert.DoesNotContain(text, c => c > 127);
    }

    [Fact]
    public void RunBatSwitchesToUtf8ForANonLatinPath()
    {
        new ServerCreationService().WriteRunBat(_folder, 1, 2, Russian + ".jar");

        var bytes = File.ReadAllBytes(Path.Combine(_folder, "run.bat"));

        Assert.Equal((byte)'@', bytes[0]); // no BOM: cmd would choke on it
        Assert.StartsWith("@echo off\r\nchcp 65001 >nul\r\njava ",
            System.Text.Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void RunBatIsUnchangedForAPlainPath()
    {
        new ServerCreationService().WriteRunBat(_folder, 1, 2, "server.jar");

        Assert.DoesNotContain("chcp", File.ReadAllText(Path.Combine(_folder, "run.bat")));
    }
}

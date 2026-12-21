using System.IO.Compression;
using System.Text.Json;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Answers from GeyserMC, and from its jars, in shapes that used to fail without a reason.</summary>
public class GeyserAnswerTests
{
    [Theory]
    [InlineData("{\"versions\":[\"2.2.0\",\"2.2.3\"]}", "2.2.3")]
    [InlineData("{\"versions\":[]}", null)]
    [InlineData("{}", null)]
    public void AProjectWithNoVersionsHasNoLatest(string answer, string? latest)
    {
        using var doc = JsonDocument.Parse(answer);

        Assert.Equal(latest, GeyserDownloadsApi.LatestVersionIn(doc.RootElement));
    }

    [Fact]
    public void AListOfMinecraftRangesMeansAnyOfThem()
    {
        var jar = Path.Combine(Path.GetTempPath(), "mcsl-hydraulic-" + Guid.NewGuid().ToString("N") + ".jar");
        try
        {
            using (var zip = ZipFile.Open(jar, ZipArchiveMode.Create))
            using (var meta = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open()))
                meta.Write("{\"id\":\"hydraulic\",\"depends\":{\"minecraft\":[\"1.21.1\",\"1.21.4\"]}}");

            var range = HydraulicService.ReadRequiredMinecraft(jar);

            Assert.True(MinecraftRange.Satisfies("1.21.4", range));
            Assert.False(MinecraftRange.Satisfies("1.20.1", range));
        }
        finally { File.Delete(jar); }
    }
}

using System.IO.Compression;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Which versions may open a world. Getting one wrong damages it without a word.</summary>
public class WorldVersionOrderTests
{
    /// <summary>Mojang's own order around the two places where dates mislead.</summary>
    private static readonly List<MinecraftVersion> Versions =
        new[] { "26.4.1", "26.4.1-rc-4", "26.4", "26.4-snapshot-3", "26.3", "26.2", "26.1.2", "26.2-snapshot-1",
                "26.1.1", "26.1", "1.21.11", "1.21.11-rc2", "1.21.11-pre3", "25w46a", "1.21.10", "1.14 Pre-Release 1", "1.9" }
            .Select(id => new MinecraftVersion { Id = id }).ToList();

    [Theory]
    [InlineData("26.4.1", "26.4.1", false)]
    [InlineData("26.1", "26.4.1", true)]           // the one the game itself opens without a warning
    [InlineData("26.4.1", "1.21.11", false)]
    [InlineData("1.21.10", "1.21.11", true)]       // as text, "10" and "9" sort the other way round
    [InlineData("1.9", "1.21.10", true)]
    [InlineData("26.1.2", "26.2-snapshot-1", true)]   // came out two days later and is the older one
    [InlineData("26.2-snapshot-1", "26.1.2", false)]
    [InlineData("1.21.11-pre3", "1.21.11", true)]
    [InlineData("1.21.10", "25w46a", true)]
    [InlineData("1.21.11", "25w46a", false)]
    public void TheNumberDecidesAndThenMojangsOrder(string candidate, string world, bool older) =>
        Assert.Equal(older, WorldVersionOrder.IsOlder(candidate, world, Versions));

    [Fact]
    public void AVersionNobodyKnowsIsNotTakenForFine() =>
        Assert.Null(WorldVersionOrder.IsOlder("1.21.11", "Combat Test 8c", Versions));

    /// <summary>A world keeps the version's name for people, and Mojang's list has its id.</summary>
    [Theory]
    [InlineData("26.4 Snapshot 3", "26.4-snapshot-3")]
    [InlineData("26.4.1 Release Candidate 4", "26.4.1-rc-4")]
    [InlineData("1.21.11 Release Candidate 2", "1.21.11-rc2")]
    [InlineData("1.21.11 Pre-Release 3", "1.21.11-pre3")]
    [InlineData("1.14 Pre-Release 1", "1.14 Pre-Release 1")]
    [InlineData("26.2-snapshot-1", "26.2-snapshot-1")]
    [InlineData("25w46a", "25w46a")]
    public void TheNameInAWorldIsFoundInTheList(string name, string id) =>
        Assert.Equal(id, WorldVersionOrder.Find(name, Versions)?.Id);

    [Fact]
    public void AJarSaysWhichWorldFormatItWrites()
    {
        var folder = Directory.CreateTempSubdirectory("mcl-jar").FullName;
        try
        {
            var jar = Path.Combine(folder, "server.jar");
            TestJars.Write(jar, 4786);
            Assert.Equal(4786, WorldVersionOrder.WorldFormatOf(jar));

            File.WriteAllText(jar, "not a jar");
            Assert.Null(WorldVersionOrder.WorldFormatOf(jar));
            Assert.Null(WorldVersionOrder.WorldFormatOf(Path.Combine(folder, "none.jar")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

/// <summary>A jar with nothing but the file that says its version.</summary>
internal static class TestJars
{
    public static void Write(string path, int worldVersion)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("version.json").Open());
        writer.Write($$"""{"id":"x","world_version":{{worldVersion}}}""");
    }
}

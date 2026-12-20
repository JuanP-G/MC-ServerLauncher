using McServerLauncher.Models.Store;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>A hand-written store file with a null in it.</summary>
public class StoreOverrideNullTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-store-").FullName;

    private string Write(string name, string json)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void ANullFieldInTheTagsDoesNotBreakTheStore()
    {
        var path = Write("store-tags.json", """
            {"version":1,"tags":[null,
              {"id":"maps","kind":null,"keywords":null,"categories":[null,"map"],"labels":null,
               "clientSide":null,"serverSide":null,"facets":null,"projectTypes":null}]}
            """);

        var tags = new StoreTagService(path);

        var found = tags.Classify(new StoreItem { Title = "x", Categories = ["map"] });
        Assert.Equal("maps", Assert.Single(found).Id);
        Assert.Equal("maps", StoreTagService.LabelFor(found[0]));
    }

    [Fact]
    public void ANullEntryInTheSummariesDoesNotBreakTheStore()
    {
        var path = Write("store-summaries.json",
            """{"version":1,"summaries":{"aaa":null,"bbb":{"slug":null,"en":"A map."}}}""");

        var summaries = new StoreSummaryService(path);

        Assert.Equal(1, summaries.Count);
        Assert.Null(summaries.Curated(new StoreItem { Id = "aaa" }));
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* best-effort */ }
    }
}

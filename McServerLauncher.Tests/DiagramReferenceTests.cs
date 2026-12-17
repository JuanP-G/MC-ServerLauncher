using System.Text.Json;

namespace McServerLauncher.Tests;

/// <summary>
/// Keeps the architecture diagrams pointing at code that exists.
/// </summary>
/// <remarks>
/// Every step in <c>docs/diagrams/diagrams.json</c> names a file and a piece of code in it, and every
/// card and task of the stack names files. Renaming or moving any of them breaks nothing at build
/// time, so the diagrams would go on describing code that is not there. This cannot tell whether a
/// flow still behaves as drawn; it only notices that what it cites is gone.
/// </remarks>
public class DiagramReferenceTests
{
    [Fact]
    public void EveryStepCitesCodeThatExists()
    {
        var offenders = new List<string>();
        using var data = Load();

        foreach (var flow in data.RootElement.GetProperty("flows").EnumerateArray())
        {
            var position = 0;
            foreach (var step in flow.GetProperty("steps").EnumerateArray())
            {
                position++;
                var reference = step.GetProperty("ref");
                var path = reference.GetProperty("path").GetString()!;
                var needle = reference.GetProperty("needle").GetString()!;
                var after = reference.TryGetProperty("after", out var value) ? value.GetString() : null;

                if (!Cites(path, needle, after))
                    offenders.Add($"{flow.GetProperty("id").GetString()} step {position}: '{needle}' in {path}");
            }
        }

        Assert.True(offenders.Count == 0,
            "Edit docs/diagrams/diagrams.json, these steps cite code that is gone:\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void EveryFileOfTheStackExists()
    {
        using var data = Load();
        var stack = data.RootElement.GetProperty("stack");

        var cards = stack.GetProperty("cards").EnumerateObject()
            .SelectMany(card => Strings(card.Value, "files").Concat(Strings(card.Value, "tests")));
        var tasks = stack.GetProperty("tasks").EnumerateArray()
            .SelectMany(task => task.GetProperty("steps").EnumerateArray())
            .SelectMany(step => Strings(step, "files"));

        var missing = cards.Concat(tasks).Distinct().Where(path => !File.Exists(Full(path))).ToList();

        Assert.True(missing.Count == 0,
            "Edit docs/diagrams/diagrams.json, these files are gone:\n  " + string.Join("\n  ", missing));
    }

    private static JsonDocument Load() =>
        JsonDocument.Parse(File.ReadAllText(Full("docs/diagrams/diagrams.json")));

    private static string Full(string path) => Path.Combine(LocalizationTests.RepoRoot(), path);

    private static IEnumerable<string> Strings(JsonElement element, string property) =>
        element.GetProperty(property).EnumerateArray().Select(item => item.GetString()!);

    // The same rule as line_of in docs/diagrams/build.py: the first line that is not a comment and
    // holds the needle, looking from the first line that holds "after" when there is one.
    private static bool Cites(string path, string needle, string? after)
    {
        if (!File.Exists(Full(path))) return false;

        var lines = File.ReadAllLines(Full(path));
        var start = 0;
        if (after is not null)
        {
            start = Array.FindIndex(lines, line => line.Contains(after, StringComparison.Ordinal));
            if (start < 0) return false;
        }

        return lines.Skip(start).Any(line =>
        {
            var text = line.TrimStart();
            return line.Contains(needle, StringComparison.Ordinal) &&
                   !text.StartsWith("//") && !text.StartsWith('*') && !text.StartsWith("<!--");
        });
    }
}

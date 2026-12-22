using System.Text.RegularExpressions;

namespace McServerLauncher.Tests;

/// <summary>
/// What the GitHub workflows are allowed to do. Read as text, which is enough for files this regular
/// and needs no YAML package.
/// </summary>
public class WorkflowSafetyTests
{
    private static string Folder => Path.Combine(LocalizationTests.RepoRoot(), ".github", "workflows");

    private static string Read(string name) => File.ReadAllText(Path.Combine(Folder, name)).ReplaceLineEndings("\n");

    public static TheoryData<string> Workflows()
    {
        var names = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(Folder, "*.yml")) names.Add(Path.GetFileName(file));
        return names;
    }

    /// <summary>The jobs of a workflow: their name and their own text.</summary>
    private static Dictionary<string, string> Jobs(string name)
    {
        var yaml = Read(name);
        var jobs = yaml[(yaml.IndexOf("\njobs:\n", StringComparison.Ordinal) + "\njobs:\n".Length)..];
        return Regex.Split(jobs, @"(?m)^(?=  [A-Za-z0-9_-]+:\s*$)")
            .Where(block => Regex.IsMatch(block, @"^  [A-Za-z0-9_-]+:"))
            .ToDictionary(block => block[2..block.IndexOf(':')]);
    }

    /// <summary>A job that hangs otherwise holds its runner, and its token, for six hours.</summary>
    [Theory]
    [MemberData(nameof(Workflows))]
    public void EveryJobHasATimeLimit(string name)
    {
        var jobs = Jobs(name);
        Assert.NotEmpty(jobs);
        foreach (var (job, text) in jobs)
            Assert.True(Regex.IsMatch(text, @"(?m)^    timeout-minutes: \d+"), $"{name}: job {job}");
    }

    /// <summary>Otherwise the token stays in the clone's configuration for every later step to read.</summary>
    [Theory]
    [MemberData(nameof(Workflows))]
    public void NoCheckoutLeavesTheTokenInTheClone(string name)
    {
        var yaml = Read(name);
        Assert.Equal(Regex.Count(yaml, @"uses: actions/checkout@"),
            Regex.Count(yaml, @"persist-credentials: false"));
    }

    [Fact]
    public void OnlyTheJobThatDeploysTheSiteMayPublishPages()
    {
        var header = Read("docs.yml").Split("\njobs:\n")[0];
        var jobs = Jobs("docs.yml");

        Assert.DoesNotContain(": write", header);
        Assert.DoesNotContain(": write", jobs["build"]);
        Assert.Contains("pages: write", jobs["deploy"]);
        Assert.Contains("id-token: write", jobs["deploy"]);
    }

    /// <summary>The job that reads what third parties send can change nothing.</summary>
    [Fact]
    public void TheStatisticsAreCollectedWithoutAWriteToken()
    {
        var header = Read("stats.yml").Split("\njobs:\n")[0];
        var jobs = Jobs("stats.yml");

        Assert.Contains("contents: read", header);
        Assert.DoesNotContain(": write", header);
        Assert.Contains("collect_stats.py", jobs["collect"]);
        Assert.DoesNotContain(": write", jobs["collect"]);
        Assert.Contains("contents: write", jobs["publish"]);
        Assert.DoesNotContain("python", jobs["publish"]);
    }
}

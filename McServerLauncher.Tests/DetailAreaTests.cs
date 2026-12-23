using System.Text.RegularExpressions;
using McServerLauncher.ViewModels;
using Xunit;

namespace McServerLauncher.Tests;

/// <summary>The detail area: its view model asks for panels instead of building them.</summary>
public class DetailAreaTests
{
    private static string App(params string[] parts) =>
        Path.Combine([LocalizationTests.RepoRoot(), "McServerLauncher", .. parts]);

    [Theory]
    [InlineData("MainViewModel.cs")]
    [InlineData("DetailAreaViewModel.cs")]
    public void TheViewModelBuildsNoPanel(string file)
    {
        var source = File.ReadAllText(App("ViewModels", file));

        Assert.DoesNotContain("new NewServerView(", source);
        Assert.DoesNotContain("new ServerSettingsView(", source);
        Assert.DoesNotContain("new DeleteServerDialog(", source);
    }

    /// <summary>
    /// A control inside the window that reaches up to it for a command: the control's own file has no
    /// window in it, so ViewBindingPathTests cannot follow the path and a moved command went unseen.
    /// </summary>
    [Fact]
    public void WhatAControlAsksOfTheWindowExists()
    {
        var found = 0;
        foreach (var file in Directory.GetFiles(App("Views"), "*.axaml", SearchOption.AllDirectories))
        {
            var asked = Regex.Matches(File.ReadAllText(file),
                @"\{Binding DataContext\.([\w.]+), *RelativeSource=\{RelativeSource +AncestorType=Window\}");
            foreach (var path in asked.Select(m => m.Groups[1].Value))
            {
                var type = typeof(MainViewModel);
                foreach (var step in path.Split('.'))
                {
                    var property = type.GetProperty(step);
                    Assert.True(property is not null,
                        $"{Path.GetFileName(file)} binds '{path}' and {type.Name} has no '{step}'");
                    type = property!.PropertyType;
                }
                found++;
            }
        }

        Assert.True(found > 0, "no control reaches up to the window any more: this test checks nothing");
    }
}

using System.Reflection;
using System.Text.RegularExpressions;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// Every name the Players tab and the player profile bind to exists on the view model they bind to.
/// </summary>
/// <remarks>
/// Both views are <c>x:CompileBindings="False"</c>: a mistyped name raises nothing, and the field
/// just stays empty — indistinguishable from the history recording nothing.
/// </remarks>
public class PlayersTabBindingTests
{
    private static string View(string file) =>
        File.ReadAllText(Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher", "Views", file));

    private static IEnumerable<string> BoundNames(string markup) =>
        Regex.Matches(markup, @"\{Binding !?([A-Za-z0-9_.]+)")
            .Select(m => m.Groups[1].Value)
            .Distinct();

    /// <summary>Every item template in a view, which each bind to a row rather than to the server.</summary>
    private static IReadOnlyList<string> Templates(string markup) =>
        Regex.Matches(markup, @"<DataTemplate[^>]*>[\s\S]*?</DataTemplate>").Select(m => m.Value).ToList();

    private static string Outside(string markup, IEnumerable<string> templates)
    {
        foreach (var template in templates) markup = markup.Replace(template, "");
        return markup;
    }

    private static void AssertResolves(Type type, string path, string where)
    {
        var current = type;
        foreach (var part in path.Split('.'))
        {
            // An interface does not list what it takes from the ones it extends (a list's Count).
            var property = current.GetInterfaces().Prepend(current)
                .Select(t => t.GetProperty(part, BindingFlags.Public | BindingFlags.Instance)).FirstOrDefault(p => p is not null);
            Assert.True(property is not null,
                $"{current.Name} has no property «{part}», which {where} binds to ({path})");
            current = property!.PropertyType;
        }
    }

    /// <summary>What the pieces of the profile bind to, when it is not the profile itself.</summary>
    private static readonly Dictionary<string, Type> Pieces = new()
    {
        ["Activity"] = typeof(PlayerActivityViewModel),
        ["Curiosities"] = typeof(StatListViewModel),
    };

    /// <summary>The profile, the pieces of it with a context of their own and their templates.</summary>
    [Theory]
    [InlineData("PlayerDetailsView.axaml", typeof(PlayerDetailsViewModel))]
    [InlineData("StatListView.axaml", typeof(StatListViewModel))]
    [InlineData("GamePictureView.axaml", typeof(GameRowViewModel))]
    public void EveryNameTheProfileBindsToExists(string file, Type context)
    {
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var seen = 0;

        void Walk(System.Xml.Linq.XElement element, Type type)
        {
            // Every template of these views says what it is of.
            if (element.Name.LocalName == "DataTemplate")
                type = (string?)element.Attribute("DataType") is { } of
                    ? typeof(PlayerDetailsViewModel).Assembly.GetType("McServerLauncher.ViewModels." + of["vm:".Length..], true)!
                    : typeof(object);

            // The style of the lines of a list is theirs, the same as their template.
            if (element.Name.LocalName == "Style" && (string?)element.Attribute("Selector") is { } on && on.EndsWith("ContentPresenter"))
                type = element.Ancestors().First(e => e.Name.LocalName == "ItemsControl").Descendants()
                    .Where(e => e.Name.LocalName == "DataTemplate").Select(e => (string)e.Attribute("DataType")!)
                    .Select(of => typeof(PlayerDetailsViewModel).Assembly.GetType("McServerLauncher.ViewModels." + of["vm:".Length..], true)!)
                    .First();

            // Its own context is asked for from the one it is in.
            if (element.Attribute("DataContext") is { } own)
            {
                var name = BoundNames(own.Value).Single();
                AssertResolves(type, name, file);
                type = Pieces.GetValueOrDefault(name) ?? type.GetProperty(name)!.PropertyType;
            }
            foreach (var attribute in element.Attributes().Where(a => a.Name.LocalName != "DataContext" && a.Name != x + "DataType"))
            {
                foreach (var name in BoundNames(attribute.Value))
                {
                    AssertResolves(type, name, file);
                    seen++;
                }
                foreach (Match m in Regex.Matches(attribute.Value, @"\{Binding #Profile\.DataContext\.([A-Za-z0-9_.]+)"))
                    AssertResolves(typeof(PlayerDetailsViewModel), m.Groups[1].Value, file);
            }
            foreach (var child in element.Elements()) Walk(child, type);
        }

        Walk(System.Xml.Linq.XDocument.Parse(View(file)).Root!, context);
        Assert.True(seen > 0);
    }

    /// <summary>
    /// The whole tab now, not just the one card it used to be worth checking.
    /// </summary>
    /// <remarks>
    /// It became worth checking all of it when the tab moved out of MainWindow.axaml into its own
    /// view: there is no longer any need to cut a card out of a nine-hundred-line file to know what
    /// the context is. Outside an item template the context is the server's players; inside one it is a row,
    /// except for the reaches back up through <c>DataContext.</c>, which are those again.
    /// </remarks>
    [Fact]
    public void EveryNameThePlayersTabBindsToExists()
    {
        var view = View("PlayersTabView.axaml");
        var templates = Templates(view);
        Assert.NotEmpty(templates);

        foreach (var name in BoundNames(Outside(view, templates)))
            AssertResolves(typeof(ServerPlayersViewModel), name, "the Players tab");

        foreach (var template in templates)
            foreach (var name in BoundNames(template))
            {
                if (name.StartsWith("DataContext.", StringComparison.Ordinal))
                    AssertResolves(typeof(ServerPlayersViewModel), name["DataContext.".Length..],
                        "a row of the Players tab");
                else
                    AssertResolves(typeof(PlayerRowViewModel), name, "a player's row");
            }

        Assert.Contains("DataContext.History.OpenCommand", view);
    }

    /// <summary>The pieces the rows, the cards and the profile share are all about one player.</summary>
    [Theory]
    [InlineData("PlayerHeadView.axaml")]
    [InlineData("PlayerActionsView.axaml")]
    [InlineData("PlayerBanQuestion.axaml")]
    public void EveryNameAPlayersPiecesBindToExists(string file)
    {
        var names = BoundNames(View(file)).ToList();
        Assert.NotEmpty(names);
        foreach (var name in names) AssertResolves(typeof(PlayerRowViewModel), name, file);
    }

    [Fact]
    public void TheProfileAndTheListsTakeTurns()
    {
        var view = View("PlayersTabView.axaml");
        Assert.Contains("IsVisible=\"{Binding History.HasDetails}\"", view);
        Assert.Contains("IsVisible=\"{Binding !History.HasDetails}\"", view);
        AssertResolves(typeof(ServerPlayersViewModel), "History.HasDetails", "the Players tab");
        AssertResolves(typeof(ServerPlayersViewModel), "History.Details", "the Players tab");
    }

    /// <summary>
    /// The tab is the only thing that builds the player list, and it says when it is on screen.
    /// </summary>
    /// <remarks>
    /// If this view stopped calling <c>EnsureLoaded</c> the list would simply be empty, and a list
    /// that is empty because nobody asked for it looks exactly like a history that recorded nothing.
    /// </remarks>
    [Fact]
    public void TheTabAsksForItsListWhenItIsShown()
    {
        var code = File.ReadAllText(Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher",
            "Views", "PlayersTabView.axaml.cs"));
        Assert.Contains("EnsureLoaded()", code);
        Assert.Contains("DataContextChanged", code);
    }
}

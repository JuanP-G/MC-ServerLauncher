using System.Text.RegularExpressions;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The names the rail, the tunnels screen and About bind to, checked against what they bind to.
/// </summary>
/// <remarks>
/// All three views are <c>x:CompileBindings="False"</c>, so a mistyped name raises nothing: the
/// screen just shows nothing, or a button silently does nothing. The views cannot be rendered here
/// (the headless font manager cannot create the icon font), so the names are read from the markup.
/// </remarks>
public class SectionBindingTests
{
    private static string View(string file) =>
        File.ReadAllText(Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher", "Views", file));

    /// <summary>
    /// The property or command paths bound with <c>{Binding Name}</c> or <c>{Binding Child.Name}</c> in a
    /// piece of markup. Ancestor bindings (<c>DataContext.</c>) are ViewBindingPathTests' to check.
    /// </summary>
    private static IEnumerable<string> Bound(string xaml) =>
        Regex.Matches(xaml, @"\{Binding (!?)([\w.]+)[,}]").Select(m => m.Groups[2].Value)
            .Where(path => !path.StartsWith("DataContext.", StringComparison.Ordinal)).Distinct();

    private static void AssertAllExist(Type type, IEnumerable<string> names)
    {
        Assert.NotEmpty(names);
        foreach (var path in names)
        {
            var at = type;
            foreach (var step in path.Split('.'))
            {
                var property = at.GetProperty(step);
                Assert.True(property is not null, $"{at.Name} has no '{step}', and the view binds '{path}'");
                at = property!.PropertyType;
            }
        }
    }

    [Fact]
    public void TunnelsViewBindsToTheTunnelsViewModelOrItsRows()
    {
        var xaml = View("TunnelsView.axaml");

        // Each item template binds to the row, the suggestion or the way into the account; the rest to
        // the screen itself.
        var rowStart = xaml.IndexOf("<ItemsControl ItemsSource=\"{Binding Rows}\">",
            StringComparison.Ordinal);
        var rowEnd = xaml.IndexOf("</ItemsControl>", rowStart, StringComparison.Ordinal);
        var sugStart = xaml.IndexOf("<ItemsControl ItemsSource=\"{Binding Suggestions}\">",
            StringComparison.Ordinal);
        var sugEnd = xaml.IndexOf("</ItemsControl>", sugStart, StringComparison.Ordinal);
        var laneStart = xaml.IndexOf("<ItemsControl ItemsSource=\"{Binding Lanes}\">", StringComparison.Ordinal);
        var laneEnd = xaml.IndexOf("</ItemsControl>", laneStart, StringComparison.Ordinal);
        Assert.True(rowStart > 0 && sugStart > 0 && laneStart > 0,
            "ya no están las listas de la pantalla de túneles");

        var regionStart = xaml.IndexOf("<ItemsControl ItemsSource=\"{Binding Network.Regions}\">",
            StringComparison.Ordinal);
        Assert.True(regionStart > 0, "ya no está la rejilla de regiones de Playit");
        var regionEnd = xaml.IndexOf("</ItemsControl>", regionStart, StringComparison.Ordinal);

        var noticeStart = xaml.IndexOf("<ItemsControl ItemsSource=\"{Binding Notices}\">", StringComparison.Ordinal);
        Assert.True(noticeStart > 0, "ya no está la lista de mensajes de Playit");
        var noticeEnd = xaml.IndexOf("</ItemsControl>", noticeStart, StringComparison.Ordinal);

        var rows = xaml[rowStart..rowEnd];
        var notices = xaml[noticeStart..noticeEnd];
        var suggestions = xaml[sugStart..sugEnd];
        var lanes = xaml[laneStart..laneEnd];
        var regions = xaml[regionStart..regionEnd];
        var screen = xaml.Replace(rows, "").Replace(suggestions, "").Replace(lanes, "").Replace(regions, "")
            .Replace(notices, "");

        AssertAllExist(typeof(TunnelsViewModel), Bound(screen));
        AssertAllExist(typeof(TunnelNoticeViewModel),
            Bound(notices).Where(n => n != "Notices"));
        // The network line and page bind through the screen's Network property.
        AssertAllExist(typeof(PlayitNetworkViewModel),
            Regex.Matches(screen, @"\{Binding Network\.(\w+)[,}]").Select(m => m.Groups[1].Value).Distinct());
        AssertAllExist(typeof(PlayitRegionViewModel), Bound(regions.Replace("{Binding Network.Regions}", "")));
        AssertAllExist(typeof(TunnelRowViewModel), Bound(rows.Replace("{Binding Rows}", "")));
        AssertAllExist(typeof(TunnelSuggestionViewModel),
            Bound(suggestions.Replace("{Binding Suggestions}", "")));
        AssertAllExist(typeof(TunnelLaneViewModel), Bound(lanes.Replace("{Binding Lanes}", "")));
    }

    [Fact]
    public void AboutViewBindsToNamesThatExistOnTheMainViewModel()
    {
        var bound = Bound(View("AboutView.axaml")).ToList();
        Assert.Contains("Updates.IsCheckingUpdates", bound);   // the paths are followed, not skipped
        AssertAllExist(typeof(MainViewModel), bound);
    }

    [Fact]
    public void TheRailBindsToNamesThatExistOnTheMainViewModel()
    {
        var xaml = View("MainWindow.axaml");
        var start = xaml.IndexOf("<!-- Rail:", StringComparison.Ordinal);
        var end = xaml.IndexOf("<!-- Sections share one cell", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start, "el rail ya no está en MainWindow.axaml");

        var rail = xaml[start..end];
        AssertAllExist(typeof(MainViewModel), Bound(rail));
        // The class that shows which section is on is bound too, and is not a plain {Binding Name}.
        Assert.Matches(@"Classes\.on=""\{Binding IsTunnelsSection\}""", rail);
        Assert.Matches(@"Classes\.on=""\{Binding IsNewsSection\}""", rail);
        Assert.Contains("Command=\"{Binding ShowNewsCommand}\"", rail);
        // Five buttons, and each in its own row of the rail: two in one row would draw on top of each other.
        var rows = System.Text.RegularExpressions.Regex.Matches(rail, @"<Button Grid\.Row=""(\d)"" Classes=""rail""")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(new[] { "0", "1", "2", "4", "5" }, rows);
    }

    [Fact]
    public void NewsViewBindsToNamesThatExistOnTheScreenOrOnOneOfItsRows()
    {
        var xaml = View("NewsView.axaml");

        // The article is read through nested templates (sections, steps, changes, media), each with its own
        // row type, so a name is accepted when some type of the screen has it: enough to catch a typo.
        // The harness that renders the real view catches the finer cases at run time.
        Type[] types =
        [
            typeof(NewsViewModel), typeof(NewsEntryViewModel), typeof(NewsFilterChipViewModel),
            typeof(NewsSectionViewModel), typeof(NewsStepViewModel), typeof(NewsMediaViewModel),
            typeof(NewsChangeViewModel), typeof(NewsPullRequestViewModel), typeof(NewsNoteViewModel), typeof(NewsTagViewModel),
            typeof(NewsSideRowViewModel),
        ];

        var names = Regex.Matches(xaml, @"\{Binding (?:Selected\.)?(\w+)[,}]").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(names);

        // Bindings to the row itself ({Binding}) and to the item are not names; "Mode" is a setting.
        var missing = names.Where(n => !types.Any(t => t.GetProperty(n) is not null)).ToList();
        Assert.True(missing.Count == 0, "la vista de novedades enlaza nombres que ningún modelo tiene: " + string.Join(", ", missing));
    }

    [Fact]
    public void TheNoticeStripBindsToNamesThatExistOnTheMainAndNewsViewModels()
    {
        // The strip is a Border of MainWindow bound to MainViewModel.ShowNewsBand; what it says comes from
        // News.*, which the plain-name check does not see (it has a dot).
        var xaml = View("MainWindow.axaml");
        var start = xaml.IndexOf("IsVisible=\"{Binding ShowNewsBand}\"", StringComparison.Ordinal);
        Assert.True(start > 0, "la banda de avisos ya no está en la ventana principal");
        var end = xaml.IndexOf("<!-- What went less than well", start, StringComparison.Ordinal);
        var strip = xaml[start..end];

        var names = System.Text.RegularExpressions.Regex.Matches(strip, @"\{Binding News\.(\w+)\}")
            .Select(m => m.Groups[1].Value).Distinct().ToList();
        AssertAllExist(typeof(NewsViewModel), names);
        Assert.Contains("BandTitle", names);
        Assert.Contains("CloseBandCommand", names);
        Assert.True(typeof(MainViewModel).GetProperty("ShowNewsBand") is not null);
        Assert.True(typeof(MainViewModel).GetProperty("ShowNewsCommand") is not null);
        Assert.Contains("Command=\"{Binding ShowNewsCommand}\"", strip);
    }

    [Fact]
    public void TheRailMarkBindsToNamesThatExistOnTheNewsViewModel()
    {
        // {Binding News.X} has a dot, which the plain-name check above does not see.
        var xaml = View("MainWindow.axaml");
        var names = System.Text.RegularExpressions.Regex.Matches(xaml, @"\{Binding News\.(\w+)\}")
            .Select(m => m.Groups[1].Value).Distinct().ToList();

        AssertAllExist(typeof(NewsViewModel), names);
        Assert.Contains("BadgeStyle", names);
        Assert.Contains("HasUnread", names);
    }

    [Fact]
    public void EverySectionHasItsOwnFlagOnTheMainViewModel()
    {
        foreach (var section in Enum.GetValues<AppSection>())
            Assert.True(typeof(MainViewModel).GetProperty($"Is{section}Section") is not null,
                $"MainViewModel no tiene Is{section}Section");
    }

    [Fact]
    public void TheSectionsWithAScreenAreMountedInMainWindow()
    {
        var xaml = View("MainWindow.axaml");

        Assert.Contains("<views:TunnelsView DataContext=\"{Binding Tunnels}\"", xaml);
        Assert.Contains("<views:NewsView DataContext=\"{Binding News}\"", xaml);
        Assert.Contains("<views:AboutView", xaml);
        Assert.Contains("IsVisible=\"{Binding IsTunnelsSection}\"", xaml);
        Assert.Contains("IsVisible=\"{Binding IsNewsSection}\"", xaml);
        Assert.Contains("IsVisible=\"{Binding IsAboutSection}\"", xaml);
    }

    [Fact]
    public void SettingsNoLongerCarriesThePlayitAccount()
    {
        // The account moved to the tunnels screen; left in both, the two would show different states.
        var xaml = View("SettingsView.axaml");

        Assert.DoesNotContain("Playit", xaml);
    }

    [Fact]
    public void SettingsViewBindsToNamesThatExistOnTheSettingsViewModel()
    {
        // Names under Notifications. belong to the model and are checked in NotificationLookTests.
        var names = Bound(View("SettingsView.axaml").Replace("{Binding Name}", ""));
        AssertAllExist(typeof(SettingsViewModel), names);
    }

    [Fact]
    public void SettingsIsAScreenAndTheDialogIsGone()
    {
        var xaml = View("MainWindow.axaml");

        Assert.Contains("<views:SettingsView DataContext=\"{Binding Settings}\"", xaml);
        Assert.Contains("Command=\"{Binding ShowSettingsCommand}\"", xaml);
        Assert.False(File.Exists(Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher", "Views", "SettingsDialog.axaml")));
    }

    // --- the update check ---

    private static UpdateService.UpdateInfo Newer() => new("2.0.0", "https://example/release", null, null, null);

    [Fact]
    public async Task NothingNewerMeansUpToDate()
    {
        var (state, info) = await UpdateCheck.RunAsync(() => Task.FromResult<UpdateService.UpdateInfo?>(null));

        Assert.Equal(UpdateCheckState.UpToDate, state);
        Assert.Null(info);
    }

    [Fact]
    public async Task ANewerReleaseIsAvailableAndCarriedBack()
    {
        var (state, info) = await UpdateCheck.RunAsync(() => Task.FromResult<UpdateService.UpdateInfo?>(Newer()));

        Assert.Equal(UpdateCheckState.Available, state);
        Assert.Equal("2.0.0", info!.Version);
    }

    [Fact]
    public async Task NotBeingAbleToAskIsNeverReportedAsUpToDate()
    {
        // The button would otherwise tell someone offline that they have the latest version.
        var (state, info) = await UpdateCheck.RunAsync(
            () => throw new HttpRequestException("no connection"));

        Assert.Equal(UpdateCheckState.Failed, state);
        Assert.Null(info);
    }
}

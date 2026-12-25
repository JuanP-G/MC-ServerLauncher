using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>Choosing one of the person's worlds in the new-server panel, and what its details step offers.</summary>
[Collection("avalonia")]
public class NewServerFromWorldTests(AvaloniaFixture ui)
{
    private static readonly List<MinecraftVersion> Versions = new[]
    {
        "26.4.1:release", "26.4-snapshot-3:snapshot", "26.1:release", "1.21.11:release", "25w46a:snapshot", "1.21.10:release"
    }.Select(v => new MinecraftVersion { Id = v.Split(':')[0], Type = v.Split(':')[1], Url = "https://example.test/" }).ToList();

    private static SinglePlayerWorld World(string? version = "1.21.11", ServerType? loader = null,
        string? ownerName = "Marta_Mina", bool cheats = false, WorldProblem problem = WorldProblem.None,
        string name = "Mi mundo", string folder = "Mi mundo") => new()
        {
            Path = Path.Combine("saves", folder),
            FolderName = folder,
            Name = name,
            VersionName = version,
            Loader = loader,
            Owner = TestWorld.Owner,
            OwnerName = ownerName,
            OwnerData = OwnerData.InWorldFile,
            Cheats = cheats,
            Problem = problem,
            Difficulty = 2
        };

    private static NewServerView Panel(Task<(string, List<MinecraftVersion>)>? versions = null)
    {
        var view = new NewServerView { VersionList = () => versions ?? Task.FromResult(("26.4.1", Versions)) };
        AvaloniaFixture.WithoutIcons(view);
        return view;
    }

    private static T Named<T>(Control root, string name) where T : Control => root.FindControl<T>(name)!;

    private static IEnumerable<string> Offered(NewServerView view) =>
        ((IEnumerable<MinecraftVersion>)Named<ComboBox>(view, "VersionCombo").ItemsSource!).Select(v => v.Id);

    private static string? Picked(NewServerView view) => (Named<ComboBox>(view, "VersionCombo").SelectedItem as MinecraftVersion)?.Id;

    [Fact]
    public void TheWorldsVersionIsPickedAndNoOlderOneIsOffered() => ui.Run(() =>
    {
        var view = Panel();
        view.OnWorldChosen(World());

        Assert.Equal("1.21.11", Picked(view));
        Assert.Equal(["26.4.1", "26.1", "1.21.11"], Offered(view));
        Assert.Equal(Localizer.Get("World_VersionSame"), Named<TextBlock>(view, "WorldVersionNote").Text);
        Assert.False(Named<StackPanel>(view, "SeedPanel").IsVisible);
    });

    [Fact]
    public async Task TheListArrivingLateStillPicksTheWorldsVersion()
    {
        // The list comes from Mojang, and filling the box used to mean "pick the latest": the copy would
        // have been converted without anybody asking for it.
        var late = new TaskCompletionSource<(string, List<MinecraftVersion>)>();
        NewServerView view = null!;
        ui.Run(() => { view = Panel(late.Task); view.OnWorldChosen(World()); Assert.Null(Picked(view)); });
        late.SetResult(("26.4.1", Versions));
        await Task.Delay(50);

        ui.Run(() => Assert.Equal("1.21.11", Picked(view)));
    }

    [Fact]
    public void ShowingTheSnapshotsKeepsWhatWasPicked() => ui.Run(() =>
    {
        var view = Panel();
        view.OnWorldChosen(World());
        Named<ComboBox>(view, "VersionCombo").SelectedItem = Versions[2];

        Named<CheckBox>(view, "SnapshotsCheck").IsChecked = true;

        Assert.Equal("26.1", Picked(view));
        Assert.Equal(["26.4.1", "26.4-snapshot-3", "26.1", "1.21.11"], Offered(view));
        Assert.Equal(Localizer.Format("World_VersionNewerFmt", "26.1", "1.21.11"), Named<TextBlock>(view, "WorldVersionNote").Text);
    });

    [Fact]
    public void AWorldFromASnapshotOffersItWithoutHavingToShowThemAll() => ui.Run(() =>
    {
        var view = Panel();
        view.OnWorldChosen(World("26.4 Snapshot 3"));

        Assert.Equal("26.4-snapshot-3", Picked(view));
        Assert.Equal(["26.4.1", "26.4-snapshot-3"], Offered(view));
    });

    [Fact]
    public void AVersionMojangDoesNotListIsNotGuessed() => ui.Run(() =>
    {
        var view = Panel();
        view.OnWorldChosen(World("1.21.11-modded"));

        Assert.Null(Picked(view));
        Assert.Equal(Localizer.Format("World_VersionMissingFmt", "1.21.11-modded"), Named<TextBlock>(view, "WorldVersionNote").Text);
    });

    [Fact]
    public void ItsLoaderIsPickedAndLeavingItSaysWhatWouldBeLost() => ui.Run(() =>
    {
        var view = Panel();
        var types = Named<ServerTypePicker>(view, "TypePicker");
        types.SelectedType = ServerType.Pumpkin;
        view.OnWorldChosen(World(loader: ServerType.Fabric));

        Assert.Equal(ServerType.Fabric, types.SelectedType);
        Assert.False(Named<TextBlock>(view, "WorldModsNote").IsVisible);

        view.OnWorldChosen(World());
        Assert.Equal(ServerType.Vanilla, types.SelectedType);   // and not what a type no longer offered left behind

        view.OnWorldChosen(World(loader: ServerType.Fabric));
        types.GetVisualDescendants().OfType<RadioButton>().Concat(
            Named<Panel>(types, "CardsPanel").Children.OfType<RadioButton>()).First(c => Equals(c.Tag, ServerType.Paper)).IsChecked = true;
        Assert.True(Named<TextBlock>(view, "WorldModsNote").IsVisible);
    });

    [Fact]
    public void ServersThatDoNotOpenAGameWorldAreNotOffered() => ui.Run(() =>
    {
        var view = Panel();
        view.OnWorldChosen(World());
        var offered = Named<Panel>(Named<ServerTypePicker>(view, "TypePicker"), "CardsPanel").Children.Select(c => (ServerType)c.Tag!);

        Assert.DoesNotContain(offered, ServerTypeCatalog.IsNative);
    });

    [Theory]
    [InlineData("Marta_Mina", true, true, true)]
    [InlineData("Marta_Mina", false, true, false)]
    [InlineData(null, true, false, false)]
    public void OnlySomebodyWithCommandsInTheirWorldIsMadeOperatorWithoutAsking(string? name, bool cheats, bool offered, bool ticked) =>
        ui.Run(() =>
        {
            var view = Panel();
            view.OnWorldChosen(World(ownerName: name, cheats: cheats));

            Assert.Equal(offered, Named<StackPanel>(view, "WorldOwnerPanel").IsVisible);
            Assert.Equal(ticked, Named<CheckBox>(view, "WorldOperatorCheck").IsChecked);
        });

    [Fact]
    public void ChangingOnesMindLeavesNothingOfTheWorldBehind() => ui.Run(() =>
    {
        var view = Panel();
        view.OnWorldChosen(World("1.21.11", loader: ServerType.Fabric));
        view.ChooseCreate();

        Assert.False(Named<StackPanel>(view, "WorldPanel").IsVisible);
        Assert.False(Named<Border>(view, "WorldKeptCard").IsVisible);
        Assert.False(Named<TextBlock>(view, "WorldVersionNote").IsVisible);
        Assert.False(Named<TextBlock>(view, "WorldModsNote").IsVisible);
        Assert.True(Named<StackPanel>(view, "SeedPanel").IsVisible);
        Assert.Equal("26.4.1", Picked(view));
        Assert.Contains("1.21.10", Offered(view));
    });

    [Theory]
    [InlineData("Mi mundo", "Mi mundo", "Mi mundo")]
    [InlineData("¿Qué: tal?", "Que tal", "¿Qué tal")]
    [InlineData("???", "New World (1)", "New World (1)")]
    public void TheNameIsTheWorldsWithoutWhatAFolderCannotHave(string name, string folder, string expected) => ui.Run(() =>
    {
        if (!OperatingSystem.IsWindows()) return;   // elsewhere those characters are fine
        var view = Panel();
        view.OnWorldChosen(World(name: name, folder: folder));

        Assert.Equal(expected, Named<TextBox>(view, "NameBox").Text);
    });

    // ---------------------------------------------------------------- a copy or the same one

    [Fact]
    public void TheSameWorldHasToBeAskedForEachTime() => ui.Run(() =>
    {
        if (OperatingSystem.IsMacOS()) return;
        using var game = new TestWorld();
        var world = SinglePlayerWorldReader.Read(game.Old("Uno")) with { Loader = null };
        var view = Panel();
        view.OnWorldChosen(world);
        var (copy, same) = (Named<RadioButton>(view, "CopyWorldRadio"), Named<RadioButton>(view, "SameWorldRadio"));
        Assert.True(copy.IsChecked);
        Assert.True(same.IsEnabled);

        same.IsChecked = true;
        Assert.False(copy.IsChecked);
        view.OnWorldChosen(world);

        Assert.True(copy.IsChecked);
        Assert.False(same.IsChecked);
    });

    [Fact]
    public void WhatWouldChangeTheirWorldTakesTheChoiceAwayAndSaysWhy() => ui.Run(() =>
    {
        if (OperatingSystem.IsMacOS()) return;
        using var game = new TestWorld();
        var view = Panel();
        view.OnWorldChosen(SinglePlayerWorldReader.Read(game.Old("Uno")) with { Loader = null });
        var same = Named<RadioButton>(view, "SameWorldRadio");
        var why = Named<TextBlock>(view, "SameWorldWhyNot");
        same.IsChecked = true;

        Named<ComboBox>(view, "VersionCombo").SelectedItem = Versions[0];
        Assert.False(same.IsEnabled);
        Assert.Equal(Localizer.Format("Shared_SameVersionFmt", "1.21.11"), why.Text);

        Named<ComboBox>(view, "VersionCombo").SelectedItem = Versions[3];
        Assert.True(same.IsEnabled);
        Assert.True(same.IsChecked);   // and is still what they asked for
        Assert.False(why.IsVisible);
    });

    [Fact]
    public void OnTheirOwnWorldItsModsMatterWithTheSameLoaderToo() => ui.Run(() =>
    {
        if (OperatingSystem.IsMacOS()) return;
        using var game = new TestWorld();
        var view = Panel();
        view.OnWorldChosen(SinglePlayerWorldReader.Read(game.Old("Uno")));   // played with Fabric
        var note = Named<TextBlock>(view, "WorldModsNote");
        Assert.False(note.IsVisible);

        Named<RadioButton>(view, "SameWorldRadio").IsChecked = true;

        Assert.Equal(Localizer.Format("Shared_ModsFmt", "Fabric"), note.Text);
    });

    // ---------------------------------------------------------------- the list

    [Fact]
    public async Task TheWorldsAreShownBothWaysAndOneThatCannotBeUsedSaysWhy()
    {
        using var game = new TestWorld();
        game.Old("Antiguo");
        TestWorld.Put(game.Folder("Roto"), "level.dat", "not a world"u8.ToArray());
        WorldPickerView picker = null!;
        SinglePlayerWorld? chosen = null;
        Task reading = Task.CompletedTask;
        ui.Run(() =>
        {
            picker = new WorldPickerView { SavesFolder = game.Saves };
            AvaloniaFixture.WithoutIcons(picker);
            picker.Chosen += w => chosen = w;
            reading = picker.RefreshAsync();
        });
        await reading;

        ui.Run(() =>
        {
            foreach (var name in new[] { "Rows", "Cards" })
            {
                var buttons = picker.FindControl<Panel>(name)!.Children.Cast<Button>().ToList();
                Assert.Equal(["Antiguo", "Roto"], buttons.Select(b => ((SinglePlayerWorld)b.Tag!).FolderName));
                Assert.Equal([true, false], buttons.Select(b => b.IsEnabled));
            }
            picker.FindControl<Panel>("Cards")!.Children.OfType<Button>().First()
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        });
        Assert.Equal("Antiguo", chosen?.FolderName);
    }

    [Fact]
    public void ThePanelLooksAtNobodysWorldsUnlessToldWhere() => ui.Run(() =>
    {
        // A test, or a recording of the app, must never show the worlds of whoever runs it.
        Assert.Null(Panel().FindControl<WorldPickerView>("WorldPicker")!.SavesFolder);
        Assert.Null(new ServerPanels().SavesFolder);
    });

    [Fact]
    public void ChangingBetweenRowsAndCardsIsRemembered() => ui.Run(() =>
    {
        var kept = new List<bool>();
        var picker = Panel().WithWorlds(null, asCards: true, kept.Add).FindControl<WorldPickerView>("WorldPicker")!;
        Assert.True(picker.FindControl<Panel>("Cards")!.IsVisible);

        var list = picker.FindControl<Avalonia.Controls.Primitives.ToggleButton>("ListButton")!;
        list.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        list.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));   // pressed again: stays

        Assert.Equal([false], kept);
        Assert.True(list.IsChecked);
        Assert.True(picker.FindControl<Panel>("Rows")!.IsVisible);
        Assert.False(picker.FindControl<Panel>("Cards")!.IsVisible);
    });

    [Fact]
    public async Task AWorldFromElsewhereThatCannotBeUsedIsNotChosen()
    {
        using var game = new TestWorld();
        var bad = game.Folder("Roto");
        TestWorld.Put(bad, "level.dat", "not a world"u8.ToArray());
        var chosen = 0;
        WorldPickerView picker = null!;
        Task opening = Task.CompletedTask;
        ui.Run(() =>
        {
            picker = new WorldPickerView();
            picker.Chosen += _ => chosen++;
            opening = picker.OpenAsync(bad);
        });
        await opening;

        ui.Run(() =>
        {
            Assert.Equal(0, chosen);
            Assert.True(picker.FindControl<TextBlock>("ErrorText")!.IsVisible);
            Assert.True(picker.IsEnabled);
        });
    }
}

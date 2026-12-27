using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>Making a server around one of the person's single-player worlds.</summary>
public partial class NewServerView
{
    /// <summary>The world the server is being made around; null when it is made any other way.</summary>
    private SinglePlayerWorld? _world;

    /// <summary>Tells the panel where the person's worlds are and how they like to see them.</summary>
    internal NewServerView WithWorlds(string? savesFolder, bool asCards, Action<bool> keepLook)
    {
        WorldPicker.SavesFolder = savesFolder;
        WorldPicker.AsCards = asCards;
        WorldPicker.LookChanged += keepLook;
        _ = WorldPicker.RefreshAsync();
        return this;
    }

    /// <summary>A world was picked: on to its details.</summary>
    internal void OnWorldChosen(SinglePlayerWorld world)
    {
        DropPack();
        _world = world;
        _onPick = false;
        IsExistingMode = false;
        _onDetails = true;

        ExistingPanel.IsVisible = false;
        NewFolderPanel.IsVisible = true;
        TypePicker.IsEnabled = VersionCombo.IsEnabled = SnapshotsCheck.IsEnabled = true;

        RestrictTypes(existing: false, found: null);
        // The loader it was played with, or its mods' blocks would be lost for want of asking. Said
        // outright even for Vanilla: a type that is no longer offered would otherwise stay picked.
        TypePicker.SelectedType = world.Loader ?? ServerType.Vanilla;
        ApplyPackMode();
        FillWorld(world);
        VersionCombo.SelectedItem = null;   // what was picked for another server says nothing of this one
        PopulateVersions();
        UpdateTypeDependentOptions();
        UpdateFinalPath();
        ShowStep();
        _ = LoadVersionsAsync();
    }

    /// <summary>Forgets the world: the server is going to be made some other way.</summary>
    private void DropWorld()
    {
        _world = null;
        WorldPanel.IsVisible = WorldKeptCard.IsVisible = false;
        UpdateWorldNotes();
    }

    /// <summary>Whether the server is to open the person's own world instead of a copy.</summary>
    private bool UsesTheSameWorld => _world is not null && SameWorldRadio is { IsChecked: true, IsEnabled: true };

    /// <summary>One of the two was picked: the other lets go, as with the memory ones.</summary>
    /// <remarks>By hand, since a group of radio buttons only acts while the panel is in a window.</remarks>
    private void ChooseWorldUse(bool same)
    {
        CopyWorldRadio.IsChecked = !same;
        SameWorldRadio.IsChecked = same;
        UpdateWorldNotes();
    }

    private void FillWorld(SinglePlayerWorld world)
    {
        ChooseWorldUse(same: false);   // always asked for, never carried over from another world
        WorldPanel.IsVisible = WorldKeptCard.IsVisible = true;
        WorldName.Text = WorldText.Title(world);
        WorldFacts.Text = WorldText.Facts(world);
        WorldPicture.Child = WorldPickerView.Picture(world) is { } picture
            ? new Image { Source = picture, Stretch = Stretch.UniformToFill }
            : null;

        var there = world.OwnerData is OwnerData.InWorldFile or OwnerData.InPlayerFile;
        WorldOwnerText.Text = !there ? Localizer.Get(world.OwnerData == OwnerData.Missing ? "Msg_WorldOwnerMissing" : "World_OwnerNone")
            : world.OwnerName is { } name ? Localizer.Format("World_OwnerNamedFmt", name)
            : Localizer.Get("World_OwnerUnnamed");
        WorldOwnerText.Foreground = Brush(there ? "SemanticOk" : "SemanticWarn");

        // By name only: the list of operators needs it, and without it there is nobody to offer it to.
        WorldOwnerPanel.IsVisible = world.OwnerName is not null;
        WorldOperatorCheck.Content = Localizer.Format("World_OpFmt", world.OwnerName ?? string.Empty);
        // Only somebody who had commands in their world gets them without asking for them.
        WorldOperatorCheck.IsChecked = world.OwnerName is not null && world.Cheats;

        WorldKeptText.Text = Localizer.Format("World_KeptFmt",
            world.Hardcore ? Localizer.Get("World_Hardcore") : WorldText.Mode(world), WorldText.Difficulty(world));

        // The name comes from the world unless the person has already typed their own.
        if (string.IsNullOrWhiteSpace(NameBox.Text) || NameBox.Text == _suggestedName)
            NameBox.Text = SuggestedFor(world);
        _suggestedName = SuggestedFor(world);
    }

    /// <summary>The world's name without what a folder cannot have, or its folder's when nothing is left.</summary>
    private static string SuggestedFor(SinglePlayerWorld world) =>
        ServerNameRule.Clean(world.Name) is { Length: > 0 } name ? name : ServerNameRule.Clean(world.FolderName);

    // ---------------------------------------------------------------- the version

    /// <summary>The entry of Mojang's list the world was last played with, or null.</summary>
    private MinecraftVersion? WorldsVersion =>
        _world?.VersionName is { } name ? WorldVersionOrder.Find(name, _allVersions) : null;

    /// <summary>
    /// Offers the world's version, picked, and the newer ones: an older one would damage the copy.
    /// </summary>
    /// <remarks>
    /// When the list does not have the world's version nothing is picked. Putting in the latest would
    /// convert the copy without the person having asked for it.
    /// </remarks>
    private void PopulateWorldVersions()
    {
        var name = _world!.VersionName;
        var own = WorldsVersion;
        var before = VersionCombo.SelectedItem as MinecraftVersion;
        var offered = _allVersions.Where(v => (v.IsRelease || SnapshotsCheck.IsChecked == true || v == own)
            && (name is null || WorldVersionOrder.IsOlder(v.Id, name, _allVersions) != true)).ToList();

        VersionCombo.ItemsSource = offered;
        // What the person had picked stays when only the snapshots were shown or hidden.
        VersionCombo.SelectedItem = before is not null && offered.Contains(before) ? before : own;
        UpdateWorldNotes();
    }

    /// <summary>What the type and the version picked mean for the copy.</summary>
    private void UpdateWorldNotes()
    {
        UpdateSameWorld();
        var same = UsesTheSameWorld;
        // On a copy it matters when the loader is another; on their own world, always.
        SameWorldLanNote.IsVisible = same;
        WorldModsNote.IsVisible = _world?.Loader is { } played && (same || played != SelectedServerType());
        if (WorldModsNote.IsVisible)
            WorldModsNote.Text = Localizer.Format(same ? "Shared_ModsFmt" : "World_ModsFmt",
                ServerTypeCatalog.For(_world!.Loader!.Value).DisplayName);

        WorldVersionNote.IsVisible = _world is not null && _allVersions.Count > 0;
        // Which release is the latest says nothing to somebody who should stay on their world's.
        VersionStatus.IsVisible = !WorldVersionNote.IsVisible;
        if (!WorldVersionNote.IsVisible) return;

        var own = WorldsVersion;
        var picked = VersionCombo.SelectedItem as MinecraftVersion;
        var isOwn = own is not null && (picked is null || picked == own);
        WorldVersionNote.Text = isOwn ? Localizer.Get("World_VersionSame")
            : _world!.VersionName is not { } name ? Localizer.Get("World_VersionUnknownNote")
            : own is null || picked is null ? Localizer.Format("World_VersionMissingFmt", name)
            : Localizer.Format("World_VersionNewerFmt", picked.Id, name);
        WorldVersionNote.Foreground = isOwn ? Brush("TextFillColorSecondaryBrush") : Brush("SemanticWarn");
    }

    /// <summary>Whether the type and version picked let the server open the person's own world.</summary>
    /// <remarks>The choice is kept while it cannot be, so that trying another type does not lose it.</remarks>
    private void UpdateSameWorld()
    {
        if (_world is not { } world) return;
        var whyNot = SharedWorld.WhyNot(world, SelectedServerType(), (VersionCombo.SelectedItem as MinecraftVersion)?.Id);
        SameWorldRadio.IsEnabled = whyNot is null;
        SameWorldWhyNot.IsVisible = whyNot is not null;
        SameWorldWhyNot.Text = whyNot;
    }

    private IBrush? Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) ? found as IBrush : null;

    // ---------------------------------------------------------------- creating it

    private void WorldChange_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _onDetails = false;
        ShowStep();
    }

    private async Task CreateFromWorldAsync(NewServerPlan plan)
    {
        var world = _world!;
        var same = UsesTheSameWorld;
        // Asked for and no longer possible: a copy is not what they asked for, so it is not made for them.
        if (!same && SameWorldRadio.IsChecked == true)
        {
            Warn(SameWorldWhyNot.Text ?? string.Empty);
            return;
        }

        SetBusy(true);
        try
        {
            var asOperator = WorldOperatorCheck.IsChecked == true && world.OwnerName is not null;
            var config = same
                ? await _provisioning.CreateAroundWorldAsync(plan, world.Path, asOperator, AppendLog)
                : await _provisioning.CreateFromWorldAsync(plan, world.Path, asOperator, AppendLog);
            _log.Stop();
            Completed?.Invoke(new NewServerResult(
                config, IsNew: true,
                // Started without the mods it was played with, it would take their blocks out of their world.
                AutoStart: AutoStartCheck.IsChecked == true && !(same && world.Loader is not null),
                CreateTunnel: config.PlayitEnabled && CreateTunnelCheck.IsChecked == true));
        }
        catch (Exception ex)
        {
            AppendLog(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
            SetBusy(false);
            Warn(Localizer.Format("Msg_CreateServerError", ErrorMessages.Describe(ex)));
        }
    }
}

using System.IO;
using System.Text.RegularExpressions;
using Avalonia.Interactivity;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>Making a server from a modpack: picking it, its details, and the files it lacks.</summary>
public partial class NewServerView
{
    /// <summary>The modpack the server is being made from; null when it is made the usual way.</summary>
    private PackChoice? _pack;

    /// <summary>The form as it was when the pack turned out to be incomplete, waiting for "Create anyway".</summary>
    private NewServerPlan? _planWaiting;

    /// <summary>What to report once the missing files have been dealt with.</summary>
    private NewServerResult? _resultWaiting;

    private bool _onIncomplete;
    private bool _onFiles;
    private bool _fillingPack;

    /// <summary>The name filled in from the pack, so a different one the person typed is not overwritten.</summary>
    private string _suggestedName = string.Empty;

    /// <summary>On to choosing a modpack.</summary>
    internal void ChoosePack()
    {
        _onPick = true;
        PackPicker.Start();
        ShowStep();
    }

    // ---------------------------------------------------------------- a server from a modpack

    /// <summary>A modpack was picked and read: on to its details.</summary>
    private void OnPackChosen(PackChoice choice)
    {
        DropPack();
        DropWorld();
        _pack = choice;
        _onPick = false;
        IsExistingMode = false;
        _onDetails = true;

        ExistingPanel.IsVisible = false;
        NewFolderPanel.IsVisible = true;
        SeedPanel.IsVisible = !choice.Pack.Preview.CarriesWorld;
        TypePicker.IsEnabled = VersionCombo.IsEnabled = SnapshotsCheck.IsEnabled = true;

        FillPack(resetVersions: true);
        ApplyPackMode();
        UpdateTypeDependentOptions();
        UpdateFinalPath();
        UpdatePathWarning();
        ShowStep();
    }

    /// <summary>Shows or hides what only a pack (or only the usual way) asks for.</summary>
    private void ApplyPackMode()
    {
        var pack = _pack is not null;
        PackPanel.IsVisible = pack;
        TypePanel.IsVisible = !pack;
        if (!pack)
        {
            // A world of the person's own already has its seed too.
            SeedPanel.IsVisible = !IsExistingMode && _world is null;
            return;
        }

        SeedPanel.IsVisible = !_pack!.Pack.Preview.CarriesWorld;
    }

    /// <summary>Forgets the pack, and the file it was read from when the app was the one that downloaded it.</summary>
    private void DropPack()
    {
        if (_pack is { } old && old.Version is not null) TryDeleteDownloaded(old.Pack.Path);
        _pack = null;
        _planWaiting = null;
        _onIncomplete = false;
    }

    private static void TryDeleteDownloaded(string path)
    {
        try
        {
            if (Path.GetFullPath(path).StartsWith(Path.GetFullPath(ModpackPickerView.TempFolder), StringComparison.OrdinalIgnoreCase))
                File.Delete(path);
        }
        catch (IOException)
        {
            // A leftover in the temp folder is harmless.
        }
    }

    /// <summary>Puts what is known about the chosen pack on the screen.</summary>
    private void FillPack(bool resetVersions)
    {
        if (_pack is not { } choice) return;
        var index = choice.Pack.Index;

        PackName.Text = choice.Hit?.Title ?? index.Name;
        var loader = char.ToUpperInvariant(index.Type.ToString()[0]) + index.Type.ToString()[1..].ToLowerInvariant();
        PackFacts.Text = Localizer.Format("Pack_FactsFmt", index.GameVersion,
            string.IsNullOrEmpty(index.LoaderVersion) ? loader : $"{loader} {index.LoaderVersion}");

        PackIcon.Child = null;
        if (choice.Hit?.IconUrl is { } url)
            _ = FillPackIconAsync(url);

        PackUnknownBox.IsVisible = choice.Pack.Preview.UnknownMods > 0;
        PackUnknownText.Text = Localizer.Format("Pack_UnknownModsFmt", choice.Pack.Preview.UnknownMods);
        PackWorldNote.IsVisible = choice.Pack.Preview.CarriesWorld;

        if (resetVersions)
        {
            PackVersionPanel.IsVisible = choice.Versions.Count > 0;
            _fillingPack = true;
            PackVersionCombo.ItemsSource = choice.Versions.Select((v, i) =>
                $"{v.Number} · {v.Summary}" + (i == 0 && v.VersionType == "release" ? " · " + Localizer.Get("Pack_Recommended") : "")).ToList();
            PackVersionCombo.SelectedIndex = choice.Version is null ? -1 : choice.Versions.ToList().IndexOf(choice.Version);
            _fillingPack = false;
        }

        // The name comes from the pack unless the person has already typed their own.
        var suggestion = SuggestName(choice.Hit?.Title ?? index.Name);
        if (string.IsNullOrWhiteSpace(NameBox.Text) || NameBox.Text == _suggestedName)
            NameBox.Text = suggestion;
        _suggestedName = suggestion;
    }

    private async Task FillPackIconAsync(string url)
    {
        var bitmap = await ImageCache.GetAsync(url);
        if (bitmap is not null && _pack?.Hit?.IconUrl == url)
            PackIcon.Child = new Avalonia.Controls.Image { Source = bitmap, Stretch = Avalonia.Media.Stretch.UniformToFill };
    }

    /// <summary>
    /// A name for the server out of the pack's: Modrinth titles often carry a bracketed tag
    /// ("Better MC [FABRIC] - BMC2") that says nothing in a list of servers.
    /// </summary>
    internal static string SuggestName(string title)
    {
        var plain = Regex.Replace(title, @"\s*[\[\(][^\]\)]*[\]\)]", string.Empty);
        plain = Regex.Replace(plain, @"\s{2,}", " ").Trim(' ', '-', '–', '—');
        return plain.Length > 0 ? plain : title.Trim();
    }

    private void PackChange_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _onDetails = false;
        _onPick = true;
        ShowStep();
    }

    /// <summary>Another version of the same modpack was picked: it is downloaded and read again.</summary>
    private async void PackVersion_Changed()
    {
        if (_fillingPack || _pack is not { } choice || PackVersionCombo.SelectedIndex < 0) return;
        var version = choice.Versions[PackVersionCombo.SelectedIndex];
        if (version == choice.Version) return;

        FormPanel.IsEnabled = false;
        CreateButton.IsEnabled = false;
        PackStatus.IsVisible = true;
        PackStatus.Text = Localizer.Get("Pack_LoadingVersion");
        try
        {
            var loaded = await PackPicker.Catalog.LoadAsync(version, ModpackPickerView.TempFolder);
            if (choice.Version is not null) TryDeleteDownloaded(choice.Pack.Path);
            _pack = choice with { Version = version, Pack = loaded };
            PackStatus.IsVisible = false;
            FillPack(resetVersions: false);
            ApplyPackMode();
            UpdateTypeDependentOptions();
        }
        catch (Exception ex)
        {
            PackStatus.Text = ErrorMessages.Describe(ex);
            _fillingPack = true;
            PackVersionCombo.SelectedIndex = choice.Versions.ToList().IndexOf(choice.Version!);
            _fillingPack = false;
        }
        finally
        {
            ApplyEnabled();
        }
    }

    /// <summary>Tells the person what the pack lacks, before creating anything.</summary>
    private void ShowIncomplete(NewServerPlan plan)
    {
        _planWaiting = plan;
        var missing = _pack!.Pack.Preview.Missing;
        IncompleteBody.Text = Localizer.Format("Pack_IncompleteBodyFmt", missing.Count);
        IncompleteList.Text = string.Join(Environment.NewLine,
            missing.Select(m => $"{m.Folder}/{m.FileName}" + (m.Url is null ? string.Empty : "  " + m.Url)));
        _onIncomplete = true;
        ShowStep();
    }

    private async void CreateAnyway_Click(object? sender, RoutedEventArgs e)
    {
        if (_planWaiting is not { } plan) return;
        _onIncomplete = false;
        ShowStep();
        await CreateFromPackAsync(plan);
    }

    private void ChooseOther_Click(object? sender, RoutedEventArgs e)
    {
        _onIncomplete = false;
        _planWaiting = null;
        _onDetails = false;
        _onPick = true;
        ShowStep();
    }

    private async Task CreateFromPackAsync(NewServerPlan plan)
    {
        var choice = _pack!;
        SetBusy(true);
        try
        {
            var made = await _provisioning.CreateFromPackAsync(plan, choice.Pack.Path, choice.Pack.Index, AppendLog);
            _log.Stop();
            if (choice.Version is not null) TryDeleteDownloaded(choice.Pack.Path);

            var result = new NewServerResult(
                made.Config, IsNew: true,
                // A server that lacks files fails to start, so it is not started for them.
                AutoStart: AutoStartCheck.IsChecked == true && made.Missing.Count == 0,
                CreateTunnel: made.Config.PlayitEnabled && CreateTunnelCheck.IsChecked == true);

            if (made.Missing.Count == 0)
            {
                Completed?.Invoke(result);
                return;
            }

            _resultWaiting = result;
            _onFiles = true;
            SetBusy(false);
            ShowStep();
            FilesStep.Begin(plan.Folder, made.Missing);
        }
        catch (Exception ex)
        {
            AppendLog(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
            SetBusy(false);
            Warn(Localizer.Format("Msg_CreateServerError", ErrorMessages.Describe(ex)));
        }
    }

    private void OnFilesFinished(bool complete)
    {
        if (_resultWaiting is not { } result) return;
        _resultWaiting = null;
        FilesStep.Stop();
        Completed?.Invoke(complete ? result : result with { AutoStart = false });
    }
}

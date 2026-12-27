using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>The worlds of a Bedrock server: which one is played, bringing another and taking one away.</summary>
public partial class BedrockWorldsCard : UserControl
{
    private readonly ServerViewModel _server;
    private readonly string _group = "BedrockWorlds-" + Guid.NewGuid().ToString("N");
    private bool _busy;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public BedrockWorldsCard() : this(new ServerViewModel(new ServerConfig())) { }

    public BedrockWorldsCard(ServerViewModel server)
    {
        InitializeComponent();
        _server = server;
        ShowState();
    }

    /// <summary>Raised once the server is to play another world.</summary>
    public event Action? WorldChanged;

    /// <summary>The world list being read, for the tests to wait on.</summary>
    internal Task Loading { get; private set; } = Task.CompletedTask;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _server.PropertyChanged += OnServerChanged;
        Reload();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _server.PropertyChanged -= OnServerChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnServerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ServerViewModel.CanStart)) ShowState();
    }

    /// <summary>Reads the worlds again, away from the UI thread: it adds up the size of each.</summary>
    public void Reload() => Loading = ReloadAsync();

    private async Task ReloadAsync()
    {
        try
        {
            var folder = _server.Config.FolderPath;
            var worlds = await Task.Run(() => BedrockWorlds.List(folder));
            WorldList.Children.Clear();
            foreach (var world in worlds) WorldList.Children.Add(Row(world, isCurrent: world == worlds[0]));
            ShowState();
        }
        catch (Exception ex)
        {
            ShowError(ErrorMessages.Describe(ex));
        }
    }

    private DockPanel Row(BedrockWorld world, bool isCurrent)
    {
        var pick = new RadioButton
        {
            GroupName = _group,
            IsChecked = isCurrent,
            Tag = world,
            Content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = world.Name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis },
                    new TextBlock { Classes = { "desc" }, Text = Details(world, isCurrent) },
                }
            },
        };
        pick.IsCheckedChanged += (_, _) =>
        {
            if (pick.IsChecked == true && !isCurrent) Choose(world.Folder, seed: null);
        };

        var row = new DockPanel();
        if (world.Exists)
        {
            var export = new Button { Content = Localizer.Get("Worlds_Export"), Tag = world };
            export.Click += async (_, _) => await ExportAsync(world, isCurrent);
            DockPanel.SetDock(export, Dock.Right);
            row.Children.Add(export);
        }
        row.Children.Add(pick);
        return row;
    }

    /// <summary>"Seed 12345 · 48 MB · in use", with whatever of it is known.</summary>
    private static string Details(BedrockWorld world, bool isCurrent)
    {
        var parts = new List<string>();
        if (world.Seed is { } seed)
            parts.Add(Localizer.Format("Worlds_SeedFmt", seed.ToString(CultureInfo.InvariantCulture)));
        parts.Add(world.Exists ? ByteSize.Format(world.Bytes) : Localizer.Get("Worlds_NotMade"));
        if (isCurrent) parts.Add(Localizer.Get("Worlds_InUse"));
        return string.Join(" · ", parts);
    }

    /// <summary>What can be done now: a server reads which world to play when it starts.</summary>
    private void ShowState()
    {
        var free = _server.CanStart && !_busy;
        foreach (var pick in WorldList.Children.OfType<DockPanel>().SelectMany(r => r.Children.OfType<RadioButton>()))
            pick.IsEnabled = free;
        foreach (var export in WorldList.Children.OfType<DockPanel>().SelectMany(r => r.Children.OfType<Button>())
                     .Where(b => b is not RadioButton))
            export.IsEnabled = !_busy;
        NewButton.IsEnabled = CreateButton.IsEnabled = free;
        ImportButton.IsEnabled = !_busy;
        StoppedNote.IsVisible = !_server.CanStart;
    }

    private void Choose(string world, string? seed)
    {
        ShowError(null);
        try
        {
            // Asked again: a knock on the port can have started it since the list was drawn.
            if (!_server.CanStart) throw new UserFacingException(Localizer.Get("Worlds_NeedsStopped"));
            _server.PlayWorld(world, seed);
            WorldChanged?.Invoke();
        }
        catch (Exception ex)
        {
            ShowError(ErrorMessages.Describe(ex));
        }
        Reload();
    }

    private void New_Click(object? sender, RoutedEventArgs e)
    {
        NewPanel.IsVisible = !NewPanel.IsVisible;
        ShowError(null);
        if (NewPanel.IsVisible) NameBox.Focus();
    }

    private void Create_Click(object? sender, RoutedEventArgs e)
    {
        var name = BedrockWorlds.CleanName(NameBox.Text);
        if (name is null || BedrockWorlds.IsTaken(_server.Config.FolderPath, name))
        {
            ShowError(Localizer.Get(name is null ? "Worlds_NameEmpty" : "Worlds_NameTaken"));
            return;
        }
        Choose(name, SeedBox.Text);
        if (Error.IsVisible) return;
        NameBox.Text = SeedBox.Text = string.Empty;
        NewPanel.IsVisible = false;
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.Get("Worlds_Import"),
            FileTypeFilter = [new FilePickerFileType("Minecraft") { Patterns = ["*" + BedrockWorlds.Extension, "*.zip"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } file) await ImportAsync(file);
    }

    /// <summary>Puts the world of <paramref name="file"/> on the list, without choosing it.</summary>
    internal Task ImportAsync(string file) => WorkAsync(async () =>
    {
        var folder = _server.Config.FolderPath;
        var world = await Task.Run(() => BedrockWorlds.Import(folder, file));
        return Localizer.Format("Worlds_ImportedFmt", world);
    });

    private async Task ExportAsync(BedrockWorld world, bool isCurrent)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localizer.Get("Worlds_Export"),
            DefaultExtension = BedrockWorlds.Extension.TrimStart('.'),
            SuggestedFileName = (BedrockWorlds.CleanName(world.Name) ?? "World") + BedrockWorlds.Extension,
            FileTypeChoices = [new FilePickerFileType("Minecraft") { Patterns = ["*" + BedrockWorlds.Extension] }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        await WorkAsync(async () =>
        {
            await _server.ExportWorldAsync(world.Folder, isCurrent, path);
            return Localizer.Format("Worlds_ExportedFmt", path);
        });
    }

    /// <summary>Does something slow, saying so meanwhile and how it ended.</summary>
    private async Task WorkAsync(Func<Task<string>> work)
    {
        ShowError(null);
        _busy = true;
        ShowState();
        Say(Localizer.Get("Worlds_Working"));
        try
        {
            Say(await work());
        }
        catch (Exception ex)
        {
            Say(null);
            ShowError(ErrorMessages.Describe(ex));
        }
        finally
        {
            _busy = false;
            Reload();
            await Loading;
        }
    }

    private void Say(string? text)
    {
        StatusText.Text = text;
        StatusText.IsVisible = text is not null;
    }

    private void ShowError(string? message)
    {
        Error.Text = message;
        Error.IsVisible = message is not null;
        if (message is not null) Say(null);
    }
}

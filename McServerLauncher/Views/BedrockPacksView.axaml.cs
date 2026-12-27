using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using McServerLauncher.Localization;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>The packs of a Bedrock server: dropping them in, choosing them and putting them in order.</summary>
public partial class BedrockPacksView : UserControl
{
    private static readonly string[] Accepted = [.. BedrockPacks.Extensions, BedrockWorlds.Extension];

    public BedrockPacksView()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private BedrockPacksViewModel? Packs => DataContext as BedrockPacksViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Packs?.Refresh();
    }

    /// <summary>Another server was chosen with this tab open.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null) Packs?.Refresh();
    }

    private static List<string> FilesOf(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()
        .Where(f => Accepted.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToList();

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = Packs?.CanImport == true && FilesOf(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var files = FilesOf(e);
        if (Packs is { } packs && files.Count > 0) await packs.ImportAsync(files);
    }

    private async void Choose_Click(object? sender, RoutedEventArgs e)
    {
        if (Packs is not { } packs || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.Get("Packs_Choose"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Minecraft") { Patterns = Accepted.Select(x => "*" + x).ToList() }],
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await packs.ImportAsync(paths);
    }
}

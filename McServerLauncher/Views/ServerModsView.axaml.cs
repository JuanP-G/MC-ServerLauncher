using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>
/// The Mods (or Plugins) tab of a server, bound to <see cref="ServerModsViewModel"/>: the store on
/// one side, what is installed on the other.
/// </summary>
public partial class ServerModsView : UserControl
{
    public ServerModsView()
    {
        InitializeComponent();
        // Browse the top mods for this loader+version as soon as the view appears,
        // so results show up without the user having to search first.
        Loaded += (_, _) =>
        {
            (DataContext as ServerModsViewModel)?.EnsureLoaded();
            ShowPendingBand();
        };
        DataContextChanged += (_, _) => ShowPendingBand();
        PendingFiles.Finished += complete =>
        {
            PendingFiles.Stop();
            PendingFiles.IsVisible = false;
            ModsGrid.IsVisible = true;
            ShowPendingBand();
            if (complete) (DataContext as ServerModsViewModel)?.ReloadInstalled();
        };
    }

    /// <summary>Says so when the server was made from a modpack that still lacks files.</summary>
    private void ShowPendingBand()
    {
        if (DataContext is not ServerModsViewModel vm) return;
        var left = Services.PendingFiles.Load(vm.ServerFolder);
        PendingBand.IsVisible = left.Count > 0 && !PendingFiles.IsVisible;
        PendingText.Text = Localization.Localizer.Format("Files_BandFmt", left.Count);
    }

    private void PendingFetch_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ServerModsViewModel vm) return;
        var left = Services.PendingFiles.Load(vm.ServerFolder);
        if (left.Count == 0)
        {
            ShowPendingBand();
            return;
        }

        PendingBand.IsVisible = false;
        ModsGrid.IsVisible = false;
        PendingFiles.IsVisible = true;
        PendingFiles.Begin(vm.ServerFolder, left);
    }

    /// <summary>
    /// Opens the details page for the card that was double-clicked. Bound from the template because
    /// the card is a Border, not a Button: making the whole card a button would swallow the Install
    /// and Details buttons inside it.
    /// </summary>
    private void OnCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: ModrinthProjectViewModel project }) return;
        if (project.OpenCommand.CanExecute(null)) project.OpenCommand.Execute(null);
        e.Handled = true;
    }
}

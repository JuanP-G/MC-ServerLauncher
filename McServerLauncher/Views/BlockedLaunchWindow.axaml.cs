using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>
/// Shown instead of the main window when another copy of the app holds the claim and does not
/// answer. See <see cref="BlockedLaunchViewModel"/>.
/// </summary>
public partial class BlockedLaunchWindow : Window
{
    private readonly DispatcherTimer _timer;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public BlockedLaunchWindow()
        : this(new BlockedLaunchViewModel(() => BlockedLaunchOutcome.StillBlocked)) { }

    internal BlockedLaunchWindow(BlockedLaunchViewModel viewModel)
    {
        InitializeComponent();
        DataContext = ViewModel = viewModel;

        // Asked again on its own: the usual cause (a copy still closing) clears up within seconds,
        // and nobody should have to keep pressing a button to find that out.
        _timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher.UIThread)
        {
            Interval = BlockedLaunchViewModel.RetryInterval
        };
        _timer.Tick += (_, _) => _ = ViewModel.AskOnceAsync();
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
        viewModel.Finished += _ => _timer.Stop();
    }

    internal BlockedLaunchViewModel ViewModel { get; }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}

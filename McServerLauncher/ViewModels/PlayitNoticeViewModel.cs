using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The strip at the top of the window that says what went less than well while Playit was being
/// connected. It stops nothing, shows from every section and goes with its "x".
/// </summary>
public partial class PlayitNoticeViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    private string _text = string.Empty;

    public bool IsShown => Text.Length > 0;

    /// <summary>Replaces what the strip says; with nothing to say, the strip goes.</summary>
    public void Show(IReadOnlyList<string> notes) => Text = string.Join(Environment.NewLine, notes);

    [RelayCommand]
    private void Dismiss() => Text = string.Empty;
}

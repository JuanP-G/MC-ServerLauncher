using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace McServerLauncher.ViewModels;

/// <summary>
/// What a strip inside the window says or asks, in place of a message box: a notice that goes with its
/// "x", or a question with two buttons that the caller awaits. <c>Controls/NoticeStrip</c> draws it.
/// </summary>
public partial class NoticeViewModel : ObservableObject
{
    private TaskCompletionSource<bool>? _answer;

    [ObservableProperty] private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    private string _text = string.Empty;

    [ObservableProperty] private bool _isQuestion;
    [ObservableProperty] private string _yesText = string.Empty;
    [ObservableProperty] private string _noText = string.Empty;

    public bool IsShown => Text.Length > 0;

    /// <summary>Replaces what the strip says; with nothing to say, the strip goes.</summary>
    /// <param name="text">What to say.</param>
    /// <param name="title">The line above it, for a strip whose control does not fix one.</param>
    public void Say(string text, string title = "")
    {
        Dismiss();
        Title = title;
        Text = text;
    }

    /// <summary>Asks a yes/no question in the strip.</summary>
    /// <returns>True for yes. False for no, and for a question dismissed or replaced.</returns>
    public Task<bool> AskAsync(string question, string title, string yes, string no)
    {
        Say(question, title);
        YesText = yes;
        NoText = no;
        _answer = new TaskCompletionSource<bool>();
        IsQuestion = true;
        return _answer.Task;
    }

    [RelayCommand]
    private void Yes() => Close(true);

    /// <summary>Takes the strip away; a question still waiting is answered "no".</summary>
    [RelayCommand]
    public void Dismiss() => Close(false);

    private void Close(bool answer)
    {
        var waiting = _answer;
        _answer = null;
        IsQuestion = false;
        Text = string.Empty;
        waiting?.TrySetResult(answer);
    }
}

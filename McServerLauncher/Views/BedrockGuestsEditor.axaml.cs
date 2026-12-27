using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Views;

/// <summary>
/// Writes down who may join a Bedrock server. It only keeps the names: what is done with each is up
/// to whoever shows it.
/// </summary>
public partial class BedrockGuestsEditor : UserControl
{
    private readonly List<string> _names = new();

    /// <summary>The names on the list, in the order they were added.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>Raised with a name just added by hand.</summary>
    public event Action<string>? Added;

    /// <summary>Raised with a name just taken off by hand.</summary>
    public event Action<string>? Removed;

    public BedrockGuestsEditor()
    {
        InitializeComponent();
    }

    /// <summary>Shows <paramref name="names"/> in place of what there was, without that counting as a change.</summary>
    internal void Show(IEnumerable<string> names)
    {
        _names.Clear();
        _names.AddRange(names);
        ShowProblem(null);
        Redraw();
    }

    /// <summary>
    /// Adds what is written in the box, if anything is. False when it cannot be a name, after saying so.
    /// </summary>
    /// <remarks>
    /// Also for whoever is about to use the list: a name typed and not added is still somebody the
    /// owner meant to let in.
    /// </remarks>
    internal bool AddTyped()
    {
        if (string.IsNullOrWhiteSpace(NameInput.Text)) return true;
        if (BedrockGuestList.CleanName(NameInput.Text) is not { } name)
        {
            ShowProblem(Localizer.Get("Guests_BadName"));
            return false;
        }

        ShowProblem(null);
        NameInput.Text = string.Empty;
        if (_names.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        _names.Add(name);
        Redraw();
        Added?.Invoke(name);
        return true;
    }

    /// <summary>Says what went wrong under the box; null clears it.</summary>
    internal void ShowProblem(string? message)
    {
        Problem.Text = message;
        Problem.IsVisible = message is not null;
    }

    private void Add_Click(object? sender, RoutedEventArgs e) => AddTyped();

    private void NameInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        AddTyped();
        e.Handled = true;
    }

    private void Redraw()
    {
        Chips.Children.Clear();
        foreach (var name in _names) Chips.Children.Add(Chip(name));
        Empty.IsVisible = _names.Count == 0;
    }

    private Border Chip(string name)
    {
        var remove = new Button
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(4, 2),
            MinHeight = 0,
            Content = new FluentIcon { Icon = Icon.Dismiss, FontSize = 12 },
        };
        var tip = Localizer.Format("Guests_RemoveFmt", name);
        ToolTip.SetTip(remove, tip);
        Avalonia.Automation.AutomationProperties.SetName(remove, tip);
        remove.Click += (_, _) =>
        {
            _names.Remove(name);
            Redraw();
            Removed?.Invoke(name);
        };

        return new Border
        {
            Classes = { "guest" },
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 1, 4, 1),
            Margin = new Thickness(0, 0, 6, 6),
            Background = this.FindResource("SurfaceChip") as IBrush,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children = { new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }, remove },
            },
        };
    }
}

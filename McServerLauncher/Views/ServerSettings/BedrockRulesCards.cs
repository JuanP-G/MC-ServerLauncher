using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using McServerLauncher.Localization;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>
/// The rules of a Bedrock server's world, under its game settings.
/// </summary>
/// <remarks>
/// They act at once and are not part of Save: they are the world's and not in
/// <c>server.properties</c>, and a running server takes them while it runs. Two to a row, because there
/// are thirty-eight; the ones people look for are shown, and the rest are a button away.
/// </remarks>
internal sealed class BedrockRulesCards : StackPanel
{
    /// <summary>Below this width two rules side by side cut their sentences.</summary>
    private const double TwoColumnsFrom = 560;

    private readonly ServerViewModel _server;
    private readonly UniformGrid _common = new() { Columns = 2 };
    private readonly UniformGrid _rest = new() { Columns = 2, IsVisible = false };
    private readonly Button _more = new() { Margin = new Avalonia.Thickness(0, 4, 0, 0) };
    private readonly Dictionary<BedrockRule, Control> _controls = [];
    private bool _loading;

    public BedrockRulesCards(ServerViewModel server)
    {
        _server = server;
        Children.Add(new TextBlock
        {
            Text = Localizer.Get("Rules_Title"),
            FontWeight = FontWeight.SemiBold,
            Margin = new Avalonia.Thickness(2, 12, 0, 2),
        });
        Children.Add(new TextBlock
        {
            Classes = { "desc" },
            Text = Localizer.Get("Rules_Hint"),
            Margin = new Avalonia.Thickness(2, 0, 0, 8),
        });
        Children.Add(_common);
        Children.Add(_rest);
        Children.Add(_more);

        foreach (var rule in BedrockRules.All) (rule.Common ? _common : _rest).Children.Add(Card(rule));
        _more.Click += (_, _) =>
        {
            _rest.IsVisible = !_rest.IsVisible;
            SayMore();
        };
        SizeChanged += (_, e) => _common.Columns = _rest.Columns = e.NewSize.Width < TwoColumnsFrom ? 1 : 2;
        SayMore();
        Reload();
    }

    // Only while it is on screen: the server outlives the page.
    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _server.WorldRulesChanged += Reload;
        Reload();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        _server.WorldRulesChanged -= Reload;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Shows what is known of the rules of the world being played.</summary>
    public void Reload()
    {
        var rules = _server.WorldRules;
        _loading = true;
        try
        {
            foreach (var (rule, control) in _controls)
            {
                var value = rules.ValueOf(rule);
                if (control is ToggleSwitch toggle) toggle.IsChecked = value == "true";
                else if (control is NumericUpDown box && int.TryParse(value, out var number)) box.Value = number;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private void SayMore() => _more.Content = Localizer.Get(_rest.IsVisible ? "Rules_Fewer" : "Rules_All");

    private Border Card(BedrockRule rule)
    {
        var control = Control(rule);
        _controls[rule] = control;
        control.Classes.Add("ctl");
        AutomationProperties.SetName(control, Localizer.Get(rule.Title));

        return new Border
        {
            Classes = { "card" },
            Margin = new Avalonia.Thickness(0, 0, 8, 8),
            Child = new DockPanel
            {
                Classes = { "setting" },
                Children =
                {
                    control,
                    new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Classes = { "title" }, Text = Localizer.Get(rule.Title) },
                            new TextBlock { Classes = { "desc" }, Text = Localizer.Get(rule.Desc) },
                        }
                    },
                },
            },
        };
    }

    private Control Control(BedrockRule rule)
    {
        if (rule.IsSwitch)
        {
            var toggle = new ToggleSwitch();
            toggle.IsCheckedChanged += (_, _) => Change(rule, toggle.IsChecked == true ? "true" : "false");
            return toggle;
        }

        var box = new NumericUpDown { Width = 120, Minimum = 0, Maximum = rule.Max, Increment = 1, FormatString = "0" };
        box.ValueChanged += (_, _) =>
        {
            if (box.Value is { } value) Change(rule, value.ToString("0", CultureInfo.InvariantCulture));
        };
        return box;
    }

    private void Change(BedrockRule rule, string value)
    {
        if (!_loading) _server.SetWorldRule(rule, value);
    }
}

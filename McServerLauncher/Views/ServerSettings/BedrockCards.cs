using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using McServerLauncher.Localization;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>
/// The cards of one page of a Bedrock server's settings, built from <see cref="BedrockSettings"/>.
/// </summary>
/// <remarks>
/// Built in code because there is nothing to lay out: every card is a name, a sentence and one
/// control, and forty of them written out in XAML would be forty places for one to differ.
/// </remarks>
internal sealed class BedrockCards : StackPanel
{
    private readonly PropertyBindings _bindings;

    /// <param name="draft">What the page edits.</param>
    /// <param name="page">Whose settings to show.</param>
    public BedrockCards(ServerSettingsDraft draft, ServerSettingsPage page)
    {
        _bindings = new PropertyBindings(draft);
        foreach (var setting in BedrockSettings.On(page))
        {
            if (setting.Heading is { } heading)
                Children.Add(new TextBlock
                {
                    Text = Localizer.Get(heading),
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Avalonia.Thickness(2, 12, 0, 6),
                });
            Children.Add(Card(setting));
        }
    }

    /// <summary>Shows what the draft holds.</summary>
    public void Reload() => _bindings.Load();

    private Border Card(BedrockSetting setting)
    {
        var control = Control(setting);
        control.Classes.Add("ctl");
        // For the screen reader, and for the tests: the control alone does not say what it changes.
        Avalonia.Automation.AutomationProperties.SetName(control, Localizer.Get(setting.Title));

        var texts = new StackPanel
        {
            Children =
            {
                new TextBlock { Classes = { "title" }, Text = Localizer.Get(setting.Title) },
                new TextBlock { Classes = { "desc" }, Text = Localizer.Get(setting.Desc) },
            }
        };
        return new Border
        {
            Classes = { "card" },
            Child = new DockPanel { Classes = { "setting" }, Children = { control, texts } },
        };
    }

    private Control Control(BedrockSetting setting)
    {
        switch (setting.Control)
        {
            case BedrockControl.Toggle:
                var toggle = new ToggleSwitch();
                _bindings.Toggle(toggle, setting.Key, setting.Fallback == "true");
                return toggle;

            case BedrockControl.Choice:
                var combo = new ComboBox { Width = 200 };
                foreach (var (value, name) in setting.Choices!)
                    combo.Items.Add(new ComboBoxItem { Content = Localizer.Get(name), Tag = value });
                _bindings.Choice(combo, setting.Key, setting.Fallback);
                return combo;

            case BedrockControl.Decimal:
                var fine = Box(setting, increment: 0.05m, format: "0.##");
                fine.ParsingNumberStyle = NumberStyles.Float;
                _bindings.Decimal(fine, setting.Key, decimal.Parse(setting.Fallback, CultureInfo.InvariantCulture));
                return fine;

            default:
                var box = Box(setting, increment: 1, format: "0");
                _bindings.Number(box, setting.Key, int.Parse(setting.Fallback, CultureInfo.InvariantCulture),
                    wordForZero: setting.Control == BedrockControl.WholeOrUnlimited ? "unlimited" : null);
                return box;
        }
    }

    private static NumericUpDown Box(BedrockSetting setting, decimal increment, string format) => new()
    {
        Width = 140,
        Minimum = setting.Min,
        Maximum = setting.Max,
        Increment = increment,
        FormatString = format,
    };
}

/// <summary>A settings page that is nothing but <see cref="BedrockCards"/>.</summary>
internal sealed class BedrockSection : UserControl, IServerSettingsSection
{
    private readonly BedrockCards _cards;
    private readonly BedrockRulesCards? _rules;

    /// <param name="draft">What the page edits.</param>
    /// <param name="page">Which page it is.</param>
    /// <param name="server">The server, for the page that also has its world's rules.</param>
    public BedrockSection(ServerSettingsDraft draft, ServerSettingsPage page, ServerViewModel? server = null)
    {
        _cards = new BedrockCards(draft, page);
        if (server is not null && page == ServerSettingsPage.Game) _rules = new BedrockRulesCards(server);
        Content = _rules is null ? _cards : new StackPanel { Children = { _cards, _rules } };
        Reload();
    }

    /// <inheritdoc />
    public void Reload()
    {
        _cards.Reload();
        _rules?.Reload();
    }

    /// <inheritdoc />
    public void ShowError(string? message) { }
}

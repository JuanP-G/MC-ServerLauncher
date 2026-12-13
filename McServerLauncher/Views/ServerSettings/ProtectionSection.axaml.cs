using Avalonia.Controls;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>Horizon's own protections: its anticheat, its chat filter and what they wrote down.</summary>
public partial class ProtectionSection : UserControl, IServerSettingsSection
{
    /// <summary>What a check does with what it finds.</summary>
    internal const string Act = "act", LogOnly = "log", Off = "off";

    /// <summary>
    /// The levels a check acts at: <c>setback</c>, <c>alert</c> and <c>kick</c>. <c>combat</c> and
    /// <c>ground</c> act as they come; <c>timer</c> and <c>prediction</c> only log until given these,
    /// the ones Horizon's own documentation gives for when they are trusted.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, (string Setback, string Alert, string Kick)> Levels =
        new Dictionary<string, (string, string, string)>
        {
            ["combat"] = ("2", "5", "20"),
            ["ground"] = ("10", "15", "30"),
            ["timer"] = ("2", "5", "20"),
            ["prediction"] = ("5", "15", "60"),
        };

    private static bool ActsAsItComes(string check) => check is "combat" or "ground";

    private readonly ServerSettingsDraft _draft;
    private readonly PropertyBindings _bindings;
    private readonly List<(string Check, ComboBox Mode, Control BanRow)> _checks = new();
    private bool _showing;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public ProtectionSection() : this(new ServerSettingsDraft(new ServerConfig())) { }

    public ProtectionSection(ServerSettingsDraft draft)
    {
        InitializeComponent();
        _draft = draft;
        _bindings = new PropertyBindings(draft);

        _bindings.Toggle(AnticheatToggle, Key("anticheat.enabled"), true);
        _bindings.Toggle(AlertsToggle, Key("anticheat.alerts"), true);
        Check("combat", CombatMode, CombatBan, CombatBanRow);
        Check("ground", GroundMode, GroundBan, GroundBanRow);
        Check("timer", TimerMode, TimerBan, TimerBanRow);
        Check("prediction", PredictionMode, PredictionBan, PredictionBanRow);

        _bindings.Toggle(ChatFilterToggle, Key("chat_filter.enabled"), true);
        _bindings.Number(MuteAfterBox, Key("chat_filter.mute_after"), 2);
        _bindings.Number(MuteMinutesBox, Key("chat_filter.mute_minutes"), 10);
        _bindings.Number(TempbanAfterBox, Key("chat_filter.tempban_after"), 3);
        _bindings.Number(TempbanHoursBox, Key("chat_filter.tempban_hours"), 24);
        _bindings.Number(WindowBox, Key("chat_filter.window_minutes"), 10);

        AnticheatToggle.IsCheckedChanged += (_, _) => AnticheatDetails.IsEnabled = AnticheatToggle.IsChecked == true;
        ChatFilterToggle.IsCheckedChanged += (_, _) => ChatFilterDetails.IsEnabled = ChatFilterToggle.IsChecked == true;
        AnticheatLog.IsCheckedChanged += (_, _) => ShowLog();
        RefreshLog.Click += (_, _) => ShowLog();
        Reload();
    }

    /// <inheritdoc />
    public void Reload()
    {
        _bindings.Load();
        AnticheatDetails.IsEnabled = AnticheatToggle.IsChecked == true;
        ChatFilterDetails.IsEnabled = ChatFilterToggle.IsChecked == true;

        _showing = true;
        foreach (var (check, mode, banRow) in _checks)
        {
            var current = Mode(check);
            mode.SelectedItem = mode.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag! == current);
            banRow.IsVisible = current == Act;
        }
        _showing = false;
        ShowLog();
    }

    /// <inheritdoc />
    public void ShowError(string? message) { }

    private static string Key(string name) => HorizonConfig.TomlPrefix + name;

    private static string Key(string check, string name) => Key($"anticheat.{check}.{name}");

    private void Check(string check, ComboBox mode, ComboBox ban, Control banRow)
    {
        foreach (var name in new[] { "enabled", "setback", "alert", "kick" })
            _draft.Track(Key(check, name), _draft.FileValue(Key(check, name))?.Trim() ?? string.Empty);

        mode.Items.Add(new ComboBoxItem { Content = Localizer.Get("Prot_Act"), Tag = Act });
        mode.Items.Add(new ComboBoxItem { Content = Localizer.Get("Prot_LogOnly"), Tag = LogOnly });
        mode.Items.Add(new ComboBoxItem { Content = Localizer.Get("Prot_Off"), Tag = Off });

        // An empty value is "no line": Horizon's own, which the builds are free to change.
        ban.Items.Add(new ComboBoxItem { Content = Localizer.Get("Prot_BanDefault"), Tag = string.Empty });
        ban.Items.Add(new ComboBoxItem { Content = Localizer.Get("Prot_BanNever"), Tag = "0" });
        foreach (var kick in new[] { "2", "3", "5" })
            ban.Items.Add(new ComboBoxItem { Content = Localizer.Format("Prot_BanAtFmt", kick), Tag = kick });
        _bindings.Choice(ban, Key(check, "ban_after"), string.Empty);

        mode.SelectionChanged += (_, _) =>
        {
            if (_showing || mode.SelectedItem is not ComboBoxItem { Tag: string picked }) return;
            Pick(check, picked);
            banRow.IsVisible = picked == Act;
        };
        _checks.Add((check, mode, banRow));
    }

    /// <summary>What the draft's lines make the check do.</summary>
    private string Mode(string check)
    {
        if (string.Equals(_draft.Get(Key(check, "enabled")), "false", StringComparison.OrdinalIgnoreCase))
            return Off;

        bool Above(string name, string fallback)
        {
            var text = _draft.Get(Key(check, name));
            return double.TryParse(text.Length > 0 ? text : fallback, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var level) && level > 0;
        }

        var (setback, _, kick) = Levels[check];
        return Above("setback", ActsAsItComes(check) ? setback : "0")
               || Above("kick", ActsAsItComes(check) ? kick : "0")
            ? Act
            : LogOnly;
    }

    /// <summary>Writes into the draft the lines that make the check do what was picked.</summary>
    private void Pick(string check, string picked)
    {
        // Back to what is saved: the file's own lines return, hand-made levels included.
        string[] names = ["enabled", "setback", "alert", "kick"];
        var chosen = names.ToDictionary(n => n, n => _draft.Get(Key(check, n)));
        foreach (var name in names) _draft.Set(Key(check, name), _draft.GetSaved(Key(check, name)));
        if (Mode(check) == picked) return;
        foreach (var (name, value) in chosen) _draft.Set(Key(check, name), value);

        if (picked == Off)
        {
            // Off says it all: the levels stay as the file has them.
            foreach (var name in names) _draft.Set(Key(check, name), _draft.GetSaved(Key(check, name)));
            _draft.Set(Key(check, "enabled"), "false");
            return;
        }

        _draft.Set(Key(check, "enabled"), string.Empty);
        var (setback, alert, kick) = picked == LogOnly
            ? ("0", "0", "0")
            : ActsAsItComes(check) ? (string.Empty, string.Empty, string.Empty) : Levels[check];
        _draft.Set(Key(check, "setback"), setback);
        _draft.Set(Key(check, "alert"), alert);
        _draft.Set(Key(check, "kick"), kick);
    }

    private void ShowLog()
    {
        var table = AnticheatLog.IsChecked == true ? "anticheat" : "chat_filter";
        var lines = HorizonLogs.Tail(_draft.Live.FolderPath, table);
        LogText.Text = lines.Count > 0 ? string.Join(Environment.NewLine, lines) : Localizer.Get("Prot_LogEmpty");
        LogText.CaretIndex = LogText.Text.Length;
    }
}

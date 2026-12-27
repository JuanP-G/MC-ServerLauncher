using System.Globalization;
using Avalonia.Controls;
using McServerLauncher.Converters;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>
/// Ties controls to <c>server.properties</c> keys in a <see cref="ServerSettingsDraft"/>: each one
/// shows what the file says (or the game's default when it says nothing), and writes back into the
/// draft as it changes.
/// </summary>
/// <remarks>
/// <para>
/// What the draft is told the key holds is the value as the control would write it, not the raw
/// text of the file — see <see cref="ServerSettingsDraft.Track"/>. Otherwise a hand-written
/// <c>pvp=TRUE</c> would count as an unsaved change the moment the page is opened.
/// </para>
/// <para>
/// The defaults are the game's own, the same ones the old <c>server.properties</c> dialog used.
/// </para>
/// </remarks>
internal sealed class PropertyBindings
{
    private readonly ServerSettingsDraft _draft;
    private readonly List<Action> _loads = new();
    private bool _loading;

    public PropertyBindings(ServerSettingsDraft draft)
    {
        _draft = draft;
    }

    public void Toggle(ToggleSwitch toggle, string key, bool fallback)
    {
        var on = ServerPropertiesService.ParseBool(_draft.FileValue(key), fallback);
        _draft.Track(key, Text(on));

        toggle.IsCheckedChanged += (_, _) =>
        {
            if (!_loading) _draft.Set(key, Text(toggle.IsChecked == true));
        };
        _loads.Add(() => toggle.IsChecked = _draft.Get(key) == "true");
    }

    /// <param name="box">The control.</param>
    /// <param name="key">The line of the file.</param>
    /// <param name="fallback">What an absent line means.</param>
    /// <param name="wordForZero">
    /// The word the file uses for "no limit", shown as 0; null for a line that only takes numbers.
    /// </param>
    public void Number(NumericUpDown box, string key, int fallback, string? wordForZero = null)
    {
        string Written(int number) => number == 0 && wordForZero is not null ? wordForZero : number.ToString();
        int? Read(string? text) =>
            wordForZero is not null && string.Equals(text?.Trim(), wordForZero, StringComparison.OrdinalIgnoreCase) ? 0
            : int.TryParse(text, out var n) ? n
            : null;

        _draft.Track(key, Written(Read(_draft.FileValue(key)) ?? fallback));

        box.ValueChanged += (_, _) =>
        {
            // Empty while somebody types: nothing to write yet. WholeNumberBoxes puts the number
            // back if they leave it like that.
            if (!_loading && box.Value is { } value)
                _draft.Set(key, Written(WholeNumberConverter.ToWhole(value)));
        };
        _loads.Add(() => box.Value = Read(_draft.Get(key)) ?? fallback);
    }

    /// <summary>A number with decimals, which the file writes with a dot whatever the language.</summary>
    public void Decimal(NumericUpDown box, string key, decimal fallback)
    {
        static string Written(decimal number) => number.ToString("0.####", CultureInfo.InvariantCulture);
        static decimal? Read(string? text) =>
            decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

        _draft.Track(key, Written(Read(_draft.FileValue(key)) ?? fallback));
        box.ValueChanged += (_, _) =>
        {
            if (!_loading && box.Value is { } value) _draft.Set(key, Written(value));
        };
        _loads.Add(() => box.Value = Read(_draft.Get(key)) ?? fallback);
    }

    /// <summary>A line of text, without the spaces around it.</summary>
    /// <param name="box">The control.</param>
    /// <param name="key">The line of the file.</param>
    public void Line(TextBox box, string key)
    {
        // Commented out in the file is the same as absent, and shows as an empty box.
        _draft.Track(key, _draft.FileValue(key)?.Trim() ?? string.Empty);
        // Not TextChanged, which comes a moment later: a save right after typing would miss it.
        box.PropertyChanged += (_, e) =>
        {
            if (_loading || e.Property != TextBox.TextProperty) return;
            _draft.Set(key, box.Text?.Trim() ?? string.Empty);
        };
        _loads.Add(() => box.Text = _draft.Get(key));
    }

    /// <summary>A drop-down whose items carry the value to write in their <c>Tag</c>.</summary>
    /// <remarks>
    /// <para>
    /// A value the list does not know is kept as it is until something is picked, and the list shows
    /// nothing picked: it used to show its first item, so a server on a value it did not know read as
    /// "Peaceful" or "Survival" whatever it really played as.
    /// </para>
    /// <para>
    /// With <paramref name="numberedInOrder"/>, a number is read as the position of an item, the way
    /// Minecraft still accepts <c>difficulty=3</c> and <c>gamemode=1</c> (the items are listed in the
    /// order of those ids). It shows as that item and counts as unchanged, so the file is not rewritten
    /// unless something else is picked.
    /// </para>
    /// </remarks>
    public void Choice(ComboBox combo, string key, string fallback, bool numberedInOrder = false)
    {
        var raw = _draft.FileValue(key)?.Trim() ?? fallback;
        var byPosition = numberedInOrder && int.TryParse(raw, out var id)
            ? Items(combo).ElementAtOrDefault(id)
            : null;
        var known = Find(combo, raw) ?? byPosition;
        _draft.Track(key, known?.Tag as string ?? raw);

        combo.SelectionChanged += (_, _) =>
        {
            if (!_loading && combo.SelectedItem is ComboBoxItem { Tag: string tag }) _draft.Set(key, tag);
        };
        _loads.Add(() => combo.SelectedItem = Find(combo, _draft.Get(key)));
    }

    /// <summary>Shows every control what the draft holds, without that counting as a change.</summary>
    public void Load()
    {
        _loading = true;
        try
        {
            foreach (var load in _loads) load();
        }
        finally
        {
            _loading = false;
        }
    }

    private static IEnumerable<ComboBoxItem> Items(ComboBox combo) => combo.Items.OfType<ComboBoxItem>();

    private static ComboBoxItem? Find(ComboBox combo, string value) =>
        Items(combo).FirstOrDefault(item =>
            string.Equals(item.Tag as string, value, StringComparison.OrdinalIgnoreCase));

    private static string Text(bool value) => value ? "true" : "false";
}

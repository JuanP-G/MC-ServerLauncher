using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using McServerLauncher.Behaviors;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>
/// Everything the server card shows: the image, the name and the two lines of the MOTD with colours
/// and formatting, next to a preview made by the same control the server's header uses.
/// </summary>
/// <remarks>
/// <para>
/// Nothing is written here. The image the user picks is rendered into memory and handed to the
/// draft, the name and the MOTD go into it as they are typed, and the page writes all of it on Save
/// — so choosing an image and then discarding leaves the server exactly as it was.
/// </para>
/// <para>
/// The two text boxes hold plain text; the colours live in a <see cref="MotdDocument"/> that is kept
/// in step with every keystroke. The format bar and the colours are in
/// <c>AppearanceSection.Colors.cs</c>.
/// </para>
/// </remarks>
public partial class AppearanceSection : UserControl, IServerSettingsSection
{

    private readonly ServerSettingsDraft _draft;
    private readonly ServerIconService _icons = new();
    private readonly Func<bool> _isRunning;
    private readonly TextBox[] _boxes;

    private MotdDocument _doc = MotdDocument.FromProperties(ServerPropertiesService.DefaultMotd);

    // Style chosen from the toolbar with nothing selected: used by the next characters typed in that
    // line, then forgotten.
    private readonly MotdStyle?[] _pending = new MotdStyle?[2];
    private int _active;
    private bool _loading = true;

    private Bitmap? _icon;

    /// <summary>The green of the signal bars in the preview: the same every time, so made once.</summary>
    private static readonly IBrush SignalGreen =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(ReachabilitySignal.ReachableColour));

    /// <summary>Lets go of an icon no longer shown. A seam: in a test it records instead.</summary>
    internal Action<Bitmap> DisposeIcon { get; set; } = icon => icon.Dispose();

    /// <summary>The draft this page writes into. For tests.</summary>
    internal ServerSettingsDraft Draft => _draft;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public AppearanceSection() : this(new ServerSettingsDraft(new ServerConfig()), () => false) { }

    /// <param name="draft">What the page edits.</param>
    /// <param name="isRunning">Whether the server runs now; asked each time the page reloads.</param>
    public AppearanceSection(ServerSettingsDraft draft, Func<bool> isRunning)
    {
        InitializeComponent();
        _draft = draft;
        _isRunning = isRunning;
        _boxes = [Line1Box, Line2Box];

        // What the file says, normalised through the document: that is what Save would write back
        // untouched, so it is what counts as unchanged.
        var raw = draft.FileValue("motd");
        _doc = MotdDocument.FromProperties(
            string.IsNullOrWhiteSpace(raw) ? ServerPropertiesService.DefaultMotd : raw);
        draft.Track("motd", _doc.ToProperties());
        ExtraLinesNote.IsVisible = _doc.HadExtraLines;
        // Not Pumpkin's: its MOTD is in pumpkin.toml, which the app does not write. Horizon's is
        // saved through Horizon into server.toml.
        MotdCard.IsVisible = !ServerTypeCatalog.IsNative(draft.Live.Type) || draft.Live.Type == ServerType.Horizon;
        PreviewAsleep.IsCheckedChanged += (_, _) => Refresh();
        if (IsBedrock) BindBedrockName();

        for (var line = 0; line < _boxes.Length; line++)
        {
            var l = line;
            _boxes[l].TextChanged += (_, _) => OnTextChanged(l);
            _boxes[l].GotFocus += (_, _) => _active = l;
        }
        NameBox.TextChanged += (_, _) =>
        {
            if (_loading) return;
            ShowError(null);   // the only error here is about the name, which is being fixed
            _draft.Config.Name = NameBox.Text ?? string.Empty;
            Refresh();
        };

        SetUpColors();
        Reload();
    }

    private bool IsBedrock => ServerTypeCatalog.IsBedrock(_draft.Live.Type);

    /// <summary>
    /// A Bedrock server shows a name and no picture, so the picture goes too: offering one that nobody
    /// would ever see is worse than not having it.
    /// </summary>
    private void BindBedrockName()
    {
        ImageCard.IsVisible = false;
        BedrockNameCard.IsVisible = true;
        var saved = _draft.FileValue(BedrockServer.NameKey);
        _draft.Track(BedrockServer.NameKey,
            BedrockServer.SafeName(string.IsNullOrWhiteSpace(saved) ? BedrockServer.DefaultName : saved));
        BedrockNameBox.TextChanged += (_, _) =>
        {
            if (_loading) return;
            _draft.Set(BedrockServer.NameKey, BedrockServer.SafeName(BedrockNameBox.Text ?? string.Empty));
            Refresh();
        };
    }

    /// <inheritdoc />
    public void Reload()
    {
        _loading = true;
        if (IsBedrock) BedrockNameBox.Text = _draft.Get(BedrockServer.NameKey);
        _doc = MotdDocument.FromProperties(_draft.Get("motd"));
        _pending[0] = _pending[1] = null;
        Line1Box.Text = _doc.GetText(0);
        Line2Box.Text = _doc.GetText(1);
        NameBox.Text = _draft.Config.Name;
        ReplaceIcon(_draft.NewIcon is { } png ? ServerIconImage.Decode(png)
            : _draft.RemoveIcon ? null
            : ServerIconImage.Load(_draft.Live.FolderPath));
        ImageError.IsVisible = false;
        _hexSelection = null;   // a range of the text this replaced

        // Read again each time rather than kept from when the page was made: the server can start
        // or stop, and "join to start it" be switched on, while the page is open.
        var running = _isRunning();
        RestartNote.IsVisible = running;
        PreviewModeRow.IsVisible = Wake;
        PreviewAsleep.IsChecked = Wake && !running;
        PreviewAwake.IsChecked = Wake && running;
        _loading = false;
        Refresh();
        UpdateToolbar();
    }

    /// <inheritdoc />
    public void ShowError(string? message)
    {
        Error.Text = message;
        Error.IsVisible = message is not null;
    }

    // ---------------------------------------------------------------- preview

    /// <summary>The page's own "join to start it", saved or not: the preview shows what Save would.</summary>
    private bool Wake => _draft.Config.WakeOnDemand && !IsBedrock;

    /// <summary>Max players as the Game page has it now, or as the file says if it is not open.</summary>
    private string MaxPlayers
    {
        get
        {
            var edited = _draft.Get("max-players");
            var value = edited.Length > 0 ? edited : _draft.FileValue("max-players");
            var players = int.TryParse(value, out var n) ? n
                : IsBedrock ? BedrockServer.DefaultMaxPlayers : ServerPropertiesService.DefaultMaxPlayers;
            return players.ToString();
        }
    }

    private void Refresh()
    {
        var asleep = Wake && PreviewAsleep.IsChecked == true;
        var config = _draft.Live;

        // The sleeping preview goes through the same code the listener uses to answer the game, so
        // what is shown here cannot differ from what a player is sent.
        Preview.Motd = IsBedrock ? _draft.Get(BedrockServer.NameKey)
            : asleep
            ? WakeSign.Compose(_doc.ToProperties(), WakeSign.Notice(starting: false))
            : _doc.ToCodes();

        Line2Box.Opacity = asleep ? 0.55 : 1;
        Line2Note.IsVisible = asleep;

        Preview.ServerName = NameBox.Text;
        Preview.TypeText = ServerTypeCatalog.For(config.Type).DisplayName;
        Preview.TypeBrush = ServerTypeBrushes.For(config.Type);
        Preview.Version = config.GameVersion;
        Preview.PlayerCount = "0/" + MaxPlayers;
        Preview.SignalBrush = SignalGreen;
        Preview.Icon = _icon;

        IconImage.Source = _icon;
        IconPlaceholder.IsVisible = _icon is null;
        RemoveImageButton.IsEnabled = _icon is not null;
    }


    // ---------------------------------------------------------------- text

    private void OnTextChanged(int line)
    {
        if (_loading) return;

        var box = _boxes[line];
        _doc.SetText(line, box.Text, box.CaretIndex, _pending[line]);
        _pending[line] = null;

        // The document drops what a MOTD cannot hold (a stray §, a line break). Show the box what
        // was kept, so it never disagrees with the preview.
        var kept = _doc.GetText(line);
        if (box.Text != kept)
        {
            var caret = Math.Min(box.CaretIndex, kept.Length);
            _loading = true;
            box.Text = kept;
            box.CaretIndex = caret;
            _loading = false;
        }

        MotdChanged();
    }

    private void MotdChanged()
    {
        _draft.Set("motd", _doc.ToProperties());
        Refresh();
        UpdateToolbar();
    }

    // ---------------------------------------------------------------- image

    private async void ChangeImage_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.Get("Title_SelectImage"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(Localizer.Get("Title_SelectImage"))
                {
                    Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif"]
                }
            ]
        });

        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrEmpty(path)) return;

        try { UseImage(path); }
        catch (Exception ex)
        {
            ImageError.Text = Localizer.Format("Msg_IconCreateError", ErrorMessages.Describe(ex));
            ImageError.IsVisible = true;
        }
    }

    /// <summary>
    /// Renders the image the way the server will store it, and previews that — not the original.
    /// </summary>
    internal void UseImage(string path)
    {
        var png = _icons.RenderIcon(path);
        ImageError.IsVisible = false;
        _draft.UseIcon(png);
        ShowIcon(ServerIconImage.Decode(png));
    }

    private void RemoveImage_Click(object? sender, RoutedEventArgs e)
    {
        _draft.ClearIcon();
        ShowIcon(null);
    }

    /// <summary>Shows <paramref name="icon"/> in place of the last one, and lets the last one go.</summary>
    internal void ShowIcon(Bitmap? icon)
    {
        ReplaceIcon(icon);
        Refresh();
    }

    /// <remarks>
    /// The old image is let go only after the preview and the picture box point at the new one, so
    /// nothing draws a disposed bitmap. Every image picked or reloaded used to be left for the
    /// garbage collector, and a bitmap's pixels live outside it, where it does not hurry.
    /// </remarks>
    private void ReplaceIcon(Bitmap? icon)
    {
        var old = _icon;
        _icon = icon;
        if (old is null || ReferenceEquals(old, icon)) return;
        Preview.Icon = icon;
        IconImage.Source = icon;
        DisposeIcon(old);
    }
}

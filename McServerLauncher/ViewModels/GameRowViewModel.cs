using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using McServerLauncher.Imaging;

namespace McServerLauncher.ViewModels;

/// <summary>Something of the game on a line or a tile: what it is called, how much, and its picture.</summary>
/// <remarks>The picture is asked for when the line is drawn: of a list of three hundred, a dozen are.</remarks>
public class GameRowViewModel : ObservableObject
{
    private readonly GameArt? _art;
    private readonly GameThing _thing;
    private readonly string? _iconId;
    private Bitmap? _picture;
    private bool _asked;

    public GameRowViewModel(string label, string value, GameArt? art, string? iconId,
        GameThing thing = GameThing.Item, string? note = null)
    {
        Label = label;
        Value = value;
        Note = note;
        _art = art;
        _thing = thing;
        _iconId = iconId;
    }

    public string Label { get; }
    public string Value { get; }

    /// <summary>A few more words under or beside the value, if any.</summary>
    public string? Note { get; }

    /// <summary>
    /// Whether room is kept for a picture: only once the game's are here, and then on every line of the
    /// list alike, so the names stay in a column.
    /// </summary>
    public bool HasPictures => _art is not null;

    public Bitmap? Picture
    {
        get
        {
            if (!_asked)
            {
                _asked = true;
                if (_art is not null && _iconId is not null) _ = LoadAsync(_art, _iconId);
            }
            return _picture;
        }
    }

    private async Task LoadAsync(GameArt art, string id)
    {
        if (await art.PictureAsync(_thing, id) is not { } picture) return;
        _picture = picture;
        OnPropertyChanged(nameof(Picture));
    }
}

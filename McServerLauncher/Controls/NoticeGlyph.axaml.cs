using Avalonia.Controls;

namespace McServerLauncher.Controls;

/// <summary>
/// The picture of a notice: Discord's mark for a notice that names it, otherwise a megaphone, a warning
/// or a shield for its kind. Drawn as vectors in the control's foreground, so it takes the colour of the
/// square or the band it sits on and stays sharp at any size.
/// </summary>
public partial class NoticeGlyph : UserControl
{
    public NoticeGlyph() => InitializeComponent();
}

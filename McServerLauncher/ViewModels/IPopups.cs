using FluentIcons.Common;
using McServerLauncher.Models;

namespace McServerLauncher.ViewModels;

/// <summary>The cards that pop up in the corner of the screen when something happens.</summary>
/// <remarks>Whether one is wanted is the caller's to decide: this only shows it.</remarks>
public interface IPopups
{
    /// <summary>
    /// Whether the system takes pop-ups now. One sent while it does not is dropped, so what is only
    /// ever said once has to ask first.
    /// </summary>
    bool Allowed { get; }

    /// <summary>Shows a card. From any thread.</summary>
    /// <param name="heading">What happened, in a few words.</param>
    /// <param name="source">Where it came from: the server's name.</param>
    /// <param name="message">The detail.</param>
    /// <param name="icon">The mark beside it.</param>
    /// <param name="level">How serious it is, which decides the colour and how long it stays.</param>
    /// <param name="colours">The colours to draw the level with.</param>
    /// <param name="preview">True for the sample asked for in Settings, shown even while the system
    /// silences the rest.</param>
    void Notify(string heading, string source, string message, Icon icon, NotificationLevel level,
        NotificationSettings colours, bool preview = false);
}

namespace McServerLauncher.Models;

/// <summary>The colours the settings start from, as the hex strings <c>settings.json</c> keeps.</summary>
/// <remarks>
/// <para>
/// The four levels are the ones the rest of the app draws its status marks, panels and console lines
/// with (the <c>Semantic*</c> tokens in <c>App.axaml</c> say the same), so a notification looks like it
/// belongs to the app rather than to a palette invented for it. They are muted on purpose: bright
/// enough to read on the dark card at a glance, quiet enough not to shout.
/// </para>
/// <para>
/// Here because the settings need them. What is a valid colour, and which one a level or a console line
/// gets, is for <c>NotificationPalette</c> and <c>ConsoleColors</c>, which give these same values.
/// </para>
/// </remarks>
public static class DefaultColors
{
    /// <summary>Neither good nor bad: a calm blue.</summary>
    public const string Info = "#7BA6CE";

    /// <summary>Something went right: a soft green, also the colour of a healthy server.</summary>
    public const string Success = "#6FB57F";

    /// <summary>Worth knowing: a dull amber, the one every warning panel uses.</summary>
    public const string Warning = "#D9B665";

    /// <summary>Something is broken: a dusty red, not an alarm.</summary>
    public const string Error = "#DB7A79";

    /// <summary>Player chat in the console. Distinct from everything the server says on its own.</summary>
    public const string Chat = "#9CDCFE";

    /// <summary>Somebody joining, leaving or dying, in the console.</summary>
    public const string Players = "#C5A5F5";
}

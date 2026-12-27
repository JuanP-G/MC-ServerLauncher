namespace McServerLauncher.Services;

/// <summary>What the name of somebody on a Bedrock server looks like: an Xbox name, with its spaces.</summary>
/// <remarks>
/// Letters of any alphabet, digits, spaces between them, and the <c>#1234</c> that tells two alike
/// apart. Stricter than what may go on the guest list (<see cref="BedrockGuestList.CleanName"/>), because
/// a name read from the server ends up in a command that acts on somebody and in the name of a file:
/// nothing here is a quote, a selector (<c>@a</c>), a line break or a path separator.
/// </remarks>
internal static class XboxNames
{
    /// <summary>Whether <paramref name="name"/> is, exactly, a name of that shape.</summary>
    internal static bool IsValid(string? name) =>
        name is { Length: >= 1 and <= BedrockGuestList.MaxNameLength }
        && name[0] != ' ' && name[^1] != ' '
        && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '#' or '_' or '-' or '\''
            || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark
                or System.Globalization.UnicodeCategory.SpacingCombiningMark);
}

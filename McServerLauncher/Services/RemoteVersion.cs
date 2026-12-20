using System.Linq;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// A version name that arrived from somewhere else, before it becomes part of a path or a URL.
/// </summary>
public static class RemoteVersion
{
    /// <summary>
    /// Letters, digits and <c>. - _ +</c>, plus the space of Mojang's "1.14 Pre-Release 5": nothing
    /// that can leave a folder or start a query.
    /// </summary>
    public static bool IsSafe(string? version) =>
        version is { Length: > 0 and <= 64 } &&
        version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+' or ' ') &&
        !version.Contains("..") && version.Trim(' ', '.').Length == version.Length;

    /// <summary>The version itself, or a refusal the user can read.</summary>
    /// <exception cref="UserFacingException">It is not a version name.</exception>
    public static string Require(string? version) =>
        IsSafe(version)
            ? version!
            : throw new UserFacingException(Localizer.Format("Msg_BadRemoteVersionFmt",
                version is { Length: > 64 } ? version[..64] : version ?? string.Empty));
}

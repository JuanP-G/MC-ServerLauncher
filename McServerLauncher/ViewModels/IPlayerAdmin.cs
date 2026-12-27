namespace McServerLauncher.ViewModels;

/// <summary>
/// What an owner can do to a server's players, whichever way that server has of doing it.
/// </summary>
/// <remarks>
/// <see cref="PlayerAdmin"/> for a Java server and <see cref="BedrockPlayerAdmin"/> for a Bedrock one,
/// whose files, commands and names are all others: one of Java's lists written in its folder can take the
/// place of its own.
/// </remarks>
internal interface IPlayerAdmin
{
    /// <summary>Lets somebody in by name.</summary>
    /// <returns>Whether the name was valid and went in.</returns>
    Task<bool> AddToWhitelistAsync(string? typed);

    /// <summary>Takes somebody off the list of who may join.</summary>
    Task RemoveFromWhitelistAsync(string? typed);

    /// <summary>Switches that list on or off, keeping whoever is on it.</summary>
    Task SetWhitelistAsync(bool on);

    /// <summary>The settings page wrote <paramref name="changes"/> into server.properties.</summary>
    Task FollowSavedPropertiesAsync(IReadOnlyDictionary<string, string> changes);

    Task OpAsync(string? typed);
    Task DeopAsync(string? typed);
    Task KickAsync(string? typed);

    /// <summary>Keeps somebody out.</summary>
    /// <param name="typed">Who.</param>
    /// <param name="reason">What they will read, where the server can tell them; optional.</param>
    /// <param name="takeOpAway">Whether they stop being an operator too.</param>
    Task BanAsync(string? typed, string? reason = null, bool takeOpAway = false);

    /// <summary>Lets them in again.</summary>
    Task PardonAsync(string? typed);

    /// <summary>Forgets what was noted while the server ran.</summary>
    void ServerStopped();
}

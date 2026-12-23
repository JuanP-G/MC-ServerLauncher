namespace McServerLauncher.ViewModels;

/// <summary>Who already has a port: the name of another server on it, or null when none is.</summary>
/// <remarks>
/// Lets the page refuse a port by saying whose it is. Two servers on one Java port fail to start, or
/// to wake on demand, one of them; two on one Bedrock port end up behind one tunnel.
/// </remarks>
/// <param name="Java">Another server whose <c>server-port</c> this is.</param>
/// <param name="Bedrock">Another server whose Bedrock port this is.</param>
public sealed record PortOwners(Func<int, string?> Java, Func<int, string?> Bedrock)
{
    /// <summary>Nobody else: for a page with no other servers to ask about.</summary>
    public static readonly PortOwners None = new(_ => null, _ => null);
}

using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>Which Minecraft the person being invited plays.</summary>
public enum InviteAudience
{
    /// <summary>Java, on a computer.</summary>
    Java,

    /// <summary>Bedrock: phones, tablets, consoles and Minecraft for Windows.</summary>
    Bedrock,

    /// <summary>Not known, or a group: the message explains both.</summary>
    Anyone
}

/// <summary>Whether a player has to install something before joining.</summary>
public enum PlayerModsNeed
{
    /// <summary>Nothing: an unmodified game gets in.</summary>
    None,

    /// <summary>Some of the mods may matter to the player's game; nobody has said that they must have them.</summary>
    Maybe,

    /// <summary>The server has mods that the player's game must have too.</summary>
    Needed
}

/// <summary>What there is to tell a friend about a server.</summary>
/// <param name="JavaAddress">The public address for Java; empty when there is none.</param>
/// <param name="BedrockHost">The public address for Bedrock; empty when there is none.</param>
/// <param name="BedrockPort">Its port, which Bedrock asks for in a box of its own.</param>
/// <param name="Version">The Minecraft version; empty when it is not known.</param>
/// <param name="Type">What kind of server it is, by its own name ("Paper").</param>
/// <param name="Mods">Whether a Java player has to install anything.</param>
public sealed record Invitation(
    string? JavaAddress, string? BedrockHost, string? BedrockPort,
    string Version, string Type, PlayerModsNeed Mods)
{
    public bool HasJava => !string.IsNullOrWhiteSpace(JavaAddress);
    public bool HasBedrock => !string.IsNullOrWhiteSpace(BedrockHost);

    /// <summary>True when there are two ways in, and so a question to ask about the friend.</summary>
    public bool HasBoth => HasJava && HasBedrock;

    /// <summary>The way in that exists, when the one asked for does not.</summary>
    public InviteAudience Settle(InviteAudience asked) =>
        HasBoth ? asked : HasBedrock ? InviteAudience.Bedrock : InviteAudience.Java;

    /// <summary>
    /// The message for a friend: where to connect, with which version, whether anything has to be
    /// installed, and the page that explains the rest.
    /// </summary>
    /// <remarks>
    /// Plain text, because every chat shows its own marks differently. The page is the same for
    /// everybody: the server's address is in the message and never in the link, so our site cannot
    /// learn it from a visit.
    /// </remarks>
    /// <param name="audience">Who it is for.</param>
    /// <param name="guide">The page to link to, or null to leave it out (Telegram takes it apart).</param>
    public string Message(InviteAudience audience, string? guide)
    {
        audience = Settle(audience);
        var blocks = new List<string> { Localizer.Get("Invite_MsgHello") };

        if (audience != InviteAudience.Bedrock) blocks.Add(JavaBlock(audience));
        if (audience != InviteAudience.Java) blocks.Add(BedrockBlock(audience));
        if (guide is not null) blocks.Add(Localizer.Get("Invite_MsgGuide") + "\n" + guide);

        return string.Join("\n\n", blocks);
    }

    private string JavaBlock(InviteAudience audience)
    {
        var lines = new List<string>
        {
            Localizer.Get(audience == InviteAudience.Anyone ? "Invite_MsgIfJava" : "Invite_MsgJava"),
            Localizer.Format("Invite_MsgAddressFmt", JavaAddress)
        };
        if (!string.IsNullOrWhiteSpace(Version))
            lines.Add(Localizer.Format("Invite_MsgVersionFmt", Version, Type));
        lines.Add(Localizer.Get(Mods switch
        {
            PlayerModsNeed.Needed => "Invite_MsgModsNeeded",
            PlayerModsNeed.Maybe => "Invite_MsgModsMaybe",
            _ => "Invite_MsgModsNone"
        }));
        return string.Join("\n", lines);
    }

    private string BedrockBlock(InviteAudience audience)
    {
        var lines = new List<string>
        {
            Localizer.Get(audience == InviteAudience.Anyone ? "Invite_MsgIfBedrock" : "Invite_MsgBedrock"),
            Localizer.Format("Invite_MsgAddressFmt", BedrockHost)
        };
        if (!string.IsNullOrWhiteSpace(BedrockPort))
            lines.Add(Localizer.Format("Invite_MsgPortFmt", BedrockPort));
        return string.Join("\n", lines);
    }
}

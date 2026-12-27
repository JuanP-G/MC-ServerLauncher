namespace McServerLauncher.Models;

/// <summary>What to do when Mojang publishes a new Bedrock server. The numbers are the file format.</summary>
public enum BedrockUpdatePolicy
{
    /// <summary>Say so, and wait for the button.</summary>
    Notify = 0,

    /// <summary>Update by itself, with nobody on and after copying the world.</summary>
    Automatic = 1,

    /// <summary>Do not even look.</summary>
    Never = 2
}

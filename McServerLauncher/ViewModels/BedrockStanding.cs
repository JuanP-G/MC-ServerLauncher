using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What a player is on a Bedrock server, for their row.</summary>
/// <param name="Permission">What they may do.</param>
/// <param name="IsGuest">Whether they are on the guest list.</param>
/// <param name="ListIsOn">Whether that list counts; with it off anybody comes in.</param>
/// <param name="HasAccount">Whether the app knows their account, which is what permissions go by.</param>
public sealed record BedrockStanding(BedrockPermission Permission, bool IsGuest, bool ListIsOn, bool HasAccount);

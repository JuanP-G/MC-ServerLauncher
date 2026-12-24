namespace McServerLauncher.Models;

/// <summary>What the user gave to connect their Playit account.</summary>
/// <param name="AgentSecretKey">The key of the agent the setup code was exchanged for; null with a write key.</param>
/// <param name="AgentId">That agent's id.</param>
/// <param name="AgentOverLimit">Playit says the account holds as many agents as it allows. It works.</param>
/// <param name="WriteKey">The key pasted in a build with no setup codes; null with one.</param>
public sealed record PlayitAnswer(string? AgentSecretKey, string? AgentId, bool AgentOverLimit, string? WriteKey);

using McServerLauncher.Models;

namespace McServerLauncher.ViewModels;

/// <summary>What the new-server panel produced: the server, and what to do with it next.</summary>
/// <param name="Config">The server to register.</param>
/// <param name="IsNew">True when it was created here; false for a folder that already held a server.</param>
/// <param name="AutoStart">Start it once registered, to generate the world.</param>
/// <param name="CreateTunnel">Create its Playit tunnel once registered.</param>
public sealed record NewServerResult(ServerConfig Config, bool IsNew, bool AutoStart, bool CreateTunnel);

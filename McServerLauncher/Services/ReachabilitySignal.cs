using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>How reachable a server is, for the coloured dot beside its name.</summary>
public enum SignalKind
{
    /// <summary>The server is not running.</summary>
    Off,
    /// <summary>The server is starting or stopping.</summary>
    Transition,
    /// <summary>It runs but is meant to go through a tunnel that is not up.</summary>
    NoTunnel,
    /// <summary>It runs and players can reach it.</summary>
    Accessible,
}

/// <summary>What the signal shows: its kind, the hint to explain it, and whether to warn.</summary>
/// <param name="Kind">The kind of signal; the view model picks its colour.</param>
/// <param name="HintKey">The resource key of the hint under the dot.</param>
/// <param name="ShowTunnelWarning">Whether to draw attention to the missing tunnel.</param>
public readonly record struct ReachabilitySignal(SignalKind Kind, string HintKey, bool ShowTunnelWarning)
{
    /// <summary>The colour of a server players can reach: the green of Minecraft's own signal.</summary>
    public const string ReachableColour = "#55FF55";

    /// <summary>The colour of a server that is not running.</summary>
    public const string OffColour = "#6E7681";

    /// <summary>
    /// Computes the "signal" (real reachability): green only if the server is running and, when
    /// using Playit, the tunnel is active. If running without a tunnel, red + warning.
    /// </summary>
    /// <param name="state">What the server is doing.</param>
    /// <param name="needsPlayit">Whether friends come in through Playit, and not by the owner's own address.</param>
    /// <param name="playit">How Playit is.</param>
    public static ReachabilitySignal For(ServerState state, bool needsPlayit, PlayitState playit)
    {
        if (state != ServerState.Running)
        {
            var transitioning = state is ServerState.Starting or ServerState.Stopping;
            return transitioning
                ? new(SignalKind.Transition, "Signal_Transition", false)
                : new(SignalKind.Off, "Signal_Off", false);
        }

        return needsPlayit && playit != PlayitState.Running
            ? new(SignalKind.NoTunnel, "Signal_NoTunnel", true)
            : new(SignalKind.Accessible, "Signal_Accessible", false);
    }
}

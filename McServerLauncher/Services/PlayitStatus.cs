using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// What the tunnel panel says about Playit, worked out from the two things that can carry the
/// tunnel: the app's embedded agent, and the system's own Playit service.
/// </summary>
/// <remarks>
/// The embedded agent wins whenever the user has connected their account — that is the model this
/// app uses, and the system service is then irrelevant and must not say "not installed". Pure
/// functions of their inputs, so the mapping can be checked without a running agent.
/// </remarks>
public static class PlayitStatus
{
    /// <summary>
    /// The tunnel data-plane state as the UI should see it: the embedded agent when the account is
    /// connected, otherwise the legacy system service.
    /// </summary>
    public static PlayitState Effective(bool agentHasSecret, AgentRunState agent, PlayitState system) =>
        agentHasSecret
            ? agent switch
            {
                AgentRunState.Running => PlayitState.Running,
                AgentRunState.Downloading or AgentRunState.Starting => PlayitState.Starting,
                _ => PlayitState.Stopped
            }
            : system;

    /// <summary>The line under the tunnel row, saying what is actually forwarding traffic.</summary>
    /// <param name="agentHasSecret">Whether the embedded agent is the one in play.</param>
    /// <param name="agent">The embedded agent's state.</param>
    /// <param name="state">The effective state, from <see cref="Effective(bool, AgentRunState, PlayitState)"/>.</param>
    /// <param name="systemInstalled">Whether the system service is installed.</param>
    public static string Text(bool agentHasSecret, AgentRunState agent, PlayitState state, bool systemInstalled)
    {
        // Embedded-agent model: report what the agent is actually doing.
        if (agentHasSecret)
        {
            return agent switch
            {
                AgentRunState.Running => Localizer.Get("Playit_Active"),
                AgentRunState.Downloading => Localizer.Get("Pk_Agent_Downloading"),
                AgentRunState.Starting => Localizer.Get("Status_Starting"),
                AgentRunState.Failed => Localizer.Get("Playit_AgentFailed"),
                AgentRunState.Unsupported => Localizer.Get("Pk_Agent_Unsupported"),
                _ => Localizer.Get("Playit_AgentStopped")
            };
        }

        return state switch
        {
            PlayitState.Running => Localizer.Get(systemInstalled ? "Playit_ActiveBg" : "Playit_Active"),
            PlayitState.Starting => Localizer.Get("Status_Starting"),
            _ => Localizer.Get(systemInstalled ? "Playit_Stopped" : "Playit_NotInstalled")
        };
    }

    /// <summary>
    /// Whether the data plane of one tunnel is up: the agent that owns it decides, not whichever one
    /// the app happens to use. A tunnel that is switched off is down whatever its agent does.
    /// </summary>
    public static PlayitState Effective(PlayitApiService.TunnelOwner owner, bool disabled,
        bool agentHasSecret, AgentRunState agent, PlayitState system)
    {
        if (disabled) return PlayitState.Stopped;
        return owner switch
        {
            PlayitApiService.TunnelOwner.App => Effective(true, agent, system),
            PlayitApiService.TunnelOwner.Installed => system,
            _ => Effective(agentHasSecret, agent, system)
        };
    }

    /// <summary>What to say about a tunnel Playit has announced it will switch off or remove.</summary>
    public static string ExpiryText(PlayitApiService.ExpireNotice notice, DateTimeOffset now)
    {
        static string Day(DateTimeOffset at) => at.ToLocalTime().ToString("g");

        var text = now < notice.DisableAt
            ? Localizer.Format("Tun_Expiry_DisableFmt", Day(notice.DisableAt), Day(notice.RemoveAt))
            : Localizer.Format("Tun_Expiry_RemoveFmt", Day(notice.RemoveAt));
        var why = notice.Reason switch
        {
            "requires-premium" => "Tun_Expiry_Premium",
            "over-port-limit" => "Tun_Expiry_OverLimit",
            _ => null,
        };
        return why is null ? text : text + " " + Localizer.Get(why);
    }

    /// <summary>The resource key that says why Playit is not serving a tunnel; null when it is.</summary>
    public static string? BlockedKey(string? reason) => reason switch
    {
        null => null,
        "over-port-limit" => "Tun_Block_OverLimit",
        "requires-premium" => "Tun_Block_Premium",
        PlayitApiService.PendingReason => "Tun_Block_Pending",
        _ => "Tun_Block_Other",
    };

    /// <summary>
    /// The resource key of what stops this tunnel from carrying players, or null when nothing does
    /// (or its agent is on its way up).
    /// </summary>
    public static string? ProblemKey(PlayitApiService.TunnelOwner owner, bool disabled,
        AgentRunState agent, PlayitState system) =>
        disabled ? "Tunnel_StateDisabled"
        : owner == PlayitApiService.TunnelOwner.App
            && agent is not (AgentRunState.Running or AgentRunState.Starting or AgentRunState.Downloading)
            ? "Tunnel_StateAppAgentOff"
        : owner == PlayitApiService.TunnelOwner.Installed
            && system is not (PlayitState.Running or PlayitState.Starting)
            ? "Tunnel_StateInstalledOff"
        : null;
}

using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>How a line of the account card should read: grey for "nothing to say", then green, amber, red.</summary>
public enum AccountLevel { Idle, Ok, Warn, Bad }

/// <summary>What a button on a way in does.</summary>
public enum LaneAction { Connect, ChangeCode, Retry, Disconnect, StartService, StopService, ShowNames, ForgetKey }

/// <summary>
/// One way into the Playit account, as the card shows it: what it is, what state it is in, and what
/// can be done about it.
/// </summary>
/// <param name="Name">What the way is called.</param>
/// <param name="How">A few words on how it is connected.</param>
/// <param name="Level">The colour of its dot.</param>
/// <param name="Text">Its state, in a sentence.</param>
/// <param name="Actions">The buttons it offers, in order.</param>
/// <param name="Absent">True for a way this machine does not have, shown dimmed so the person can see
/// the other way exists.</param>
/// <param name="Accent">True when the first button is the one to press: nothing is connected yet.</param>
public sealed record AccountLane(string Name, string How, AccountLevel Level, bool Absent, string Text,
    IReadOnlyList<LaneAction> Actions, bool Accent = false);

/// <summary>The card's headline and its ways in.</summary>
public sealed record AccountCard(string Headline, AccountLevel Level, IReadOnlyList<AccountLane> Lanes)
{
    /// <summary>What Playit says is wrong with the account or an agent, one line each; "" when nothing.</summary>
    public string Notice { get; init; } = "";
}

/// <summary>
/// What the Playit account card says, worked out from facts about this machine and the last reading.
/// </summary>
/// <remarks>
/// <para>
/// The card has to answer two questions at a glance: is the account connected, and through which way.
/// There are two ways a person can have set it up — the agent this app downloads and connects with a
/// setup code, and the Playit they installed on the PC themselves — and they can have both. A third,
/// a key saved by an old version, only shows when it exists.
/// </para>
/// <para>
/// "Connected" and "active" are told apart on purpose: Playit can be installed, with its key on disk,
/// and switched off. The account can then be read, but no tunnel carries traffic, and a green
/// "connected" would hide exactly the thing the person is looking for.
/// </para>
/// A pure function of its input, so each case can be checked without a window, an agent or a network.
/// </remarks>
public static class PlayitAccountStatus
{
    /// <summary>The facts the card is made from.</summary>
    /// <param name="HasAppCode">The connect flow saved an agent key: the app's own agent is in play.</param>
    /// <param name="Agent">State of the app's agent.</param>
    /// <param name="AgentError">Why the agent failed, if it did.</param>
    /// <param name="AppRefused">Playit rejected the app's key.</param>
    /// <param name="HasInstalledKey">
    /// The installed Playit's key could be read, or its service answered without it.
    /// </param>
    /// <param name="ServiceInstalled">Playit's system service (or binary) is installed.</param>
    /// <param name="ServiceState">State of that service.</param>
    /// <param name="InstalledRefused">Playit rejected the installed agent's key.</param>
    /// <param name="InstalledReadOnly">That key can read tunnels but not change them.</param>
    /// <param name="InstalledProtected">Its key cannot be read: its tunnels are the ones its service told.</param>
    /// <param name="CanShowNames">Its key can be read with administrator permission, if the user agrees.</param>
    /// <param name="HasKeyCopy">They agreed: the app keeps a copy of that key.</param>
    /// <param name="HasSavedKey">A key saved by an older version is in use.</param>
    /// <param name="SavedRefused">Playit rejected that key.</param>
    /// <param name="Checking">There is a way in, and Playit has not answered yet.</param>
    /// <param name="RunningByHand">The agent that is up was started by the user, not by a service.</param>
    /// <param name="Installed">What the installed Playit said when it was asked for want of its key.</param>
    /// <param name="Found">There is a Playit here, though it may have no service.</param>
    public sealed record Input(
        bool HasAppCode = false, AgentRunState Agent = AgentRunState.Stopped, string? AgentError = null,
        bool AppRefused = false,
        bool HasInstalledKey = false, bool ServiceInstalled = false,
        PlayitState ServiceState = PlayitState.Stopped, bool InstalledRefused = false,
        bool InstalledReadOnly = false, bool InstalledProtected = false,
        bool CanShowNames = false, bool HasKeyCopy = false,
        bool HasSavedKey = false, bool SavedRefused = false,
        bool Checking = false, bool RunningByHand = false,
        InstalledAnswer Installed = InstalledAnswer.NotNeeded, bool Found = false)
    {
        /// <summary>
        /// The account status each way in was answered with; <c>NameKey</c> is the resource key of
        /// that way's name.
        /// </summary>
        public IReadOnlyList<(string NameKey, string Status)> Statuses { get; init; } = [];
    }

    public static AccountCard Build(Input i)
    {
        var anyWay = i.HasAppCode || i.HasInstalledKey || i.HasSavedKey;
        var lanes = new List<AccountLane> { AppLane(i, anyWay), InstalledLane(i) };
        if (i.HasSavedKey) lanes.Add(SavedLane(i));

        var (headline, level) = Headline(i, anyWay);
        // Amber only for what can stop players: an unverified email would otherwise keep it amber for good.
        var notices = Notices(i);
        if (level == AccountLevel.Ok && i.Statuses.Any(s => StopsTraffic(s.Status))) level = AccountLevel.Warn;
        return new AccountCard(headline, level, lanes) { Notice = string.Join("\n", notices) };
    }

    private static bool StopsTraffic(string status) =>
        status is "banned" or "agent-disabled" or "agent-over-limit" or "account-delete-scheduled";

    // A status this version does not know says nothing: better than showing the person Playit's word.
    private static List<string> Notices(Input i) => i.Statuses
        .Select(s => s.Status switch
        {
            "email-not-verified" => Localizer.Get("Pa_Account_Email"),
            "guest" => Localizer.Get("Pa_Account_Guest"),
            "banned" => Localizer.Get("Pa_Account_Banned"),
            "account-delete-scheduled" => Localizer.Get("Pa_Account_Delete"),
            "has-message" => Localizer.Get("Pa_Account_Message"),
            "agent-over-limit" => Localizer.Format("Pa_Account_AgentLimitFmt", Localizer.Get(s.NameKey)),
            "agent-disabled" => Localizer.Format("Pa_Account_AgentOffFmt", Localizer.Get(s.NameKey)),
            _ => null,
        })
        .OfType<string>()
        .Distinct()
        .ToList();

    private static (string, AccountLevel) Headline(Input i, bool anyWay)
    {
        if (!anyWay) return (Localizer.Get("Pa_Head_None"), AccountLevel.Idle);
        if (i.Checking) return (Localizer.Get("Pa_Head_Checking"), AccountLevel.Idle);

        var appWorks = i.HasAppCode && !i.AppRefused;
        var installedWorks = i.HasInstalledKey && !i.InstalledRefused;
        var savedWorks = i.HasSavedKey && !i.SavedRefused;
        if (!appWorks && !installedWorks && !savedWorks)
            return (Localizer.Get("Pa_Head_Refused"), AccountLevel.Bad);

        // Something carries traffic: the app's agent, or the installed service. Reading the account
        // with a key says nothing about that.
        if ((appWorks && i.Agent == AgentRunState.Running)
            || (installedWorks && i.ServiceState == PlayitState.Running && ProblemOf(i) is null))
            return (Localizer.Get("Pa_Head_Active"), AccountLevel.Ok);

        if ((appWorks && i.Agent is AgentRunState.Downloading or AgentRunState.Starting)
            || (installedWorks && (i.ServiceState == PlayitState.Starting
                || (i.ServiceState == PlayitState.Running && i.Installed == InstalledAnswer.Connecting))))
            return (Localizer.Get("Pa_Head_Starting"), AccountLevel.Warn);

        return (Localizer.Get("Pa_Head_Inactive"), AccountLevel.Warn);
    }

    private static AccountLane AppLane(Input i, bool anyWay)
    {
        var name = Localizer.Get("Pa_App_Name");
        var how = Localizer.Get("Pa_App_How");

        if (!i.HasAppCode)
            return new AccountLane(name, how, AccountLevel.Idle, Absent: true, Localizer.Get("Pa_App_None"),
                [LaneAction.Connect], Accent: !anyWay);

        var (level, text) = i.AppRefused
            ? (AccountLevel.Bad, Localizer.Get("Pa_App_Refused"))
            : i.Agent switch
            {
                AgentRunState.Running => (AccountLevel.Ok, Localizer.Get("Pa_App_Running")),
                AgentRunState.Downloading => (AccountLevel.Warn, Localizer.Get("Pk_Agent_Downloading")),
                // Still trying to reach Playit: the agent says so, and it is worth more than "starting".
                AgentRunState.Starting => (AccountLevel.Warn,
                    string.IsNullOrEmpty(i.AgentError) ? Localizer.Get("Pk_Agent_Starting") : i.AgentError),
                AgentRunState.Failed => (AccountLevel.Bad,
                    Localizer.Format("Pk_Agent_Failed", i.AgentError ?? "")),
                AgentRunState.Unsupported => (AccountLevel.Idle, Localizer.Get("Pk_Agent_Unsupported")),
                _ => (AccountLevel.Warn, Localizer.Get("Pa_App_Stopped")),
            };

        var retry = !i.AppRefused && i.Agent is AgentRunState.Failed or AgentRunState.Stopped;
        List<LaneAction> actions = retry
            ? [LaneAction.Retry, LaneAction.ChangeCode, LaneAction.Disconnect]
            : [LaneAction.ChangeCode, LaneAction.Disconnect];
        return new AccountLane(name, how, level, Absent: false, text, actions);
    }

    private static AccountLane InstalledLane(Input i)
    {
        var name = Localizer.Get("Pa_Inst_Name");
        var how = Localizer.Get("Pa_Inst_How");

        // No key is not the same as no Playit: since agent 1.1.0 its service keeps the key for
        // administrators, so what is known about the service is what decides.
        if (!i.HasInstalledKey && !i.ServiceInstalled && !i.Found)
            return new AccountLane(name, how, AccountLevel.Idle, Absent: true, Localizer.Get("Pa_Inst_None"), []);

        var (level, text) =
            ProblemOf(i) is { } problem ? problem
            // With no key and no answer nothing says it has an agent or a tunnel: a service just
            // installed runs while it waits to be set up.
            : !i.HasInstalledKey && i.ServiceState == PlayitState.Running
                ? (AccountLevel.Idle, Localizer.Get("Pa_Inst_RunningNoKey"))
            : i.InstalledRefused ? (AccountLevel.Bad, Localizer.Get("Pa_Inst_Refused"))
            : i.ServiceState == PlayitState.Running && i.RunningByHand
                ? (AccountLevel.Ok, Localizer.Get("Pa_Inst_Manual"))
            : i.ServiceState == PlayitState.Running ? (AccountLevel.Ok, Localizer.Get("Pa_Inst_On"))
            : i.ServiceState == PlayitState.Starting ? (AccountLevel.Warn, Localizer.Get("Pa_Inst_Starting"))
            : i.ServiceInstalled ? (AccountLevel.Warn, Localizer.Get("Pa_Inst_Off"))
            : (AccountLevel.Warn, Localizer.Get("Pa_Inst_NoService"));

        if (!i.HasInstalledKey && i.ServiceInstalled && i.ServiceState != PlayitState.Running)
            text += " " + Localizer.Get("Pa_Inst_NoKey");
        else if ((i.InstalledProtected || i.InstalledReadOnly) && !i.InstalledRefused && i.HasInstalledKey
                 && ProblemOf(i) is null)
            text += " " + Localizer.Get(i.InstalledProtected ? "Pa_Inst_Protected" : "Pa_Inst_ReadOnly");

        // Switching the service on and off is only offered where there is one to switch.
        // One the user started by hand is theirs to stop: there is no service to ask.
        List<LaneAction> actions = !i.ServiceInstalled || i.RunningByHand ? []
            : i.ServiceState == PlayitState.Running ? [LaneAction.StopService]
            : [LaneAction.StartService];
        if (i.HasKeyCopy) actions.Insert(0, LaneAction.ForgetKey);
        // One that is not linked to an account has no tunnels, and no key.
        else if (i.CanShowNames && i.ServiceInstalled && !i.RunningByHand && i.Installed != InstalledAnswer.NotSetUp)
            actions.Insert(0, LaneAction.ShowNames);
        return new AccountLane(name, how, level, Absent: false, text, actions);
    }

    /// <summary>What keeps the installed Playit from working although its service runs, as it told it.</summary>
    private static (AccountLevel, string)? ProblemOf(Input i) =>
        i.ServiceState != PlayitState.Running ? null : i.Installed switch
        {
            InstalledAnswer.NotSetUp => (AccountLevel.Idle, Localizer.Get("Pa_Inst_NotSetUp")),
            InstalledAnswer.Connecting => (AccountLevel.Warn, Localizer.Get("Pk_Agent_Retrying")),
            InstalledAnswer.OverLimit => (AccountLevel.Bad, Localizer.Get("Pa_Inst_OverLimit")),
            // A key in the user's folder can still read its tunnels.
            InstalledAnswer.NoAccess when !i.HasInstalledKey => (AccountLevel.Warn, Localizer.Get("Pa_Inst_NoAccess")),
            _ => null,
        };

    private static AccountLane SavedLane(Input i) =>
        new(Localizer.Get("Pa_Saved_Name"), Localizer.Get("Pa_Saved_How"),
            i.SavedRefused ? AccountLevel.Bad : AccountLevel.Ok, Absent: false,
            Localizer.Get(i.SavedRefused ? "Pa_Saved_Refused" : "Pa_Saved_State"),
            // The app's own button already forgets everything; two of them would say the same thing twice.
            i.HasAppCode ? [] : [LaneAction.Disconnect]);
}

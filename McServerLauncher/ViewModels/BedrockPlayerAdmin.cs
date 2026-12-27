using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// What an owner can do to the players of a Bedrock server: invite, operator rights, kick, keep out.
/// </summary>
/// <remarks>
/// <para>
/// It has no bans. Keeping somebody out is taking them off the guest list and off the server, which is
/// why it only works with the list switched on.
/// </para>
/// <para>
/// Permissions go by account and not by name. The server's commands only reach whoever is connected; for
/// anybody else the account has to be known, which it is once they have joined.
/// </para>
/// <para>
/// Every name in a command goes between quotes, since it can have spaces.
/// </para>
/// </remarks>
internal sealed class BedrockPlayerAdmin : IPlayerAdmin
{
    /// <summary>How long the server is given to write down what it was asked.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(450);

    private readonly IPlayerAdminHost _host;
    private readonly ServerPropertiesService _properties;

    internal BedrockPlayerAdmin(IPlayerAdminHost host, ServerPropertiesService properties)
    {
        _host = host;
        _properties = properties;
    }

    private ServerConfig Config => _host.Config;

    public void ServerStopped() { }

    /// <remarks>The page tells the server itself what it can take while it runs.</remarks>
    public Task FollowSavedPropertiesAsync(IReadOnlyDictionary<string, string> changes) => Task.CompletedTask;

    // ---------------------------------------------------------------- the guest list

    public async Task<bool> AddToWhitelistAsync(string? typed)
    {
        if (NameOrWarn(typed) is not { } name) return false;
        return await TryAsync(async () =>
        {
            if (_host.IsProcessRunning) await CommandAsync(BedrockGuestList.AddCommand(name));
            else BedrockGuestList.Add(Config.FolderPath, name);
        });
    }

    /// <remarks>
    /// Whatever is on the list can be taken off it, though this app would not have put it there: somebody
    /// may have written the file by hand.
    /// </remarks>
    public async Task RemoveFromWhitelistAsync(string? typed)
    {
        _host.Starting();
        if (BedrockGuestList.CleanName(typed) is not { } name) return;
        await TryAsync(async () =>
        {
            if (_host.IsProcessRunning) await CommandAsync(BedrockGuestList.RemoveCommand(name));
            else BedrockGuestList.Remove(Config.FolderPath, name);
        });
    }

    /// <remarks>
    /// Both at once while it runs: the command does not touch the file, which is what the next start reads.
    /// </remarks>
    public async Task SetWhitelistAsync(bool on)
    {
        _host.Starting();
        await TryAsync(async () =>
        {
            // With the list on and accounts not asked for, the server refuses to start.
            if (on && !ServerPropertiesService.GetBool(_properties.Read(Config.PropertiesPath), "online-mode", fallback: true))
                throw new UserFacingException(Localizer.Get("Bds_ListNeedsAccounts"));

            var change = new Dictionary<string, string> { [BedrockServer.GuestListKey] = on ? "true" : "false" };
            await _properties.UpdateAsync(Config.PropertiesPath, change);
            if (_host.IsProcessRunning)
                foreach (var command in BedrockServer.CommandsFor(change)) await CommandAsync(command);
        });
        _host.ResyncWhitelistSwitch();   // it flips itself when clicked, whether or not this worked
    }

    // ---------------------------------------------------------------- one player

    public Task OpAsync(string? typed) => SetPermissionAsync(typed, BedrockPermission.Operator);

    public Task DeopAsync(string? typed) => SetPermissionAsync(typed, BedrockPermission.Member);

    /// <summary>Says what a player may do.</summary>
    internal async Task SetPermissionAsync(string? typed, BedrockPermission permission)
    {
        if (NameOrWarn(typed) is not { } name) return;
        await TryAsync(async () =>
        {
            var isHere = _host.IsProcessRunning && _host.IsConnected(name);
            var account = _host.KnownUuid(name);
            if (account is null && !isHere)
                throw new UserFacingException(Localizer.Format("Msg_BedrockAccountUnknownFmt", name));

            // The file is what lasts; the command is what somebody who is playing notices.
            if (account is not null)
            {
                BedrockPermissions.Set(Config.FolderPath, account, permission);
                if (_host.IsProcessRunning) await CommandAsync(BedrockPermissions.ReloadCommand);
            }
            if (!isHere) return;
            var before = BedrockPermissions.Read(Config.FolderPath);
            await CommandAsync(BedrockPermissions.SetCommand(name, permission));
            if (account is null && WhoChanged(before, permission) is { } theirs) _host.LearnAccount(name, theirs);
        });
    }

    /// <summary>The one account the server has just given this permission to; null if there is none or several.</summary>
    /// <remarks>Without it the row would go on saying what they were, with no way to take back what was given.</remarks>
    private string? WhoChanged(IReadOnlyDictionary<string, BedrockPermission> before, BedrockPermission permission)
    {
        var changed = BedrockPermissions.Read(Config.FolderPath)
            .Where(p => p.Value == permission && (!before.TryGetValue(p.Key, out var was) || was != permission))
            .Select(p => p.Key).ToList();
        return changed.Count == 1 ? changed[0] : null;
    }

    public async Task KickAsync(string? typed)
    {
        if (NameOrWarn(typed) is not { } name) return;
        if (!_host.IsProcessRunning)
        {
            _host.Say(Localizer.Format("Msg_NeedRunningFor", Localizer.Get("Action_Kick")));
            return;
        }
        await TryAsync(() => CommandAsync(KickCommand(name)));
    }

    /// <remarks>Off the list first: kicked while still on it, they could be back before it changed.</remarks>
    public async Task BanAsync(string? typed, string? reason = null, bool takeOpAway = false)
    {
        if (NameOrWarn(typed) is not { } name) return;
        var isHere = _host.IsProcessRunning && _host.IsConnected(name);
        if (takeOpAway) await DeopAsync(name);
        await RemoveFromWhitelistAsync(name);
        if (isHere) await KickAsync(name);
    }

    public Task PardonAsync(string? typed) => AddToWhitelistAsync(typed);

    private static string KickCommand(string name) => $"kick \"{name}\"";

    // ---------------------------------------------------------------- how

    private string? NameOrWarn(string? typed)
    {
        var name = typed?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        _host.Starting();
        if (XboxNames.IsValid(name)) return name;
        _host.Say(Localizer.Get("Guests_BadName"));
        return null;
    }

    private async Task CommandAsync(string command)
    {
        _host.Echo(command);
        _host.SendToConsole(command);
        await Task.Delay(Settle);
    }

    /// <summary>Does it, says what went wrong if something did, and shows what there is now.</summary>
    private async Task<bool> TryAsync(Func<Task> what)
    {
        var isDone = false;
        try
        {
            await what();
            isDone = true;
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_PlayersError", ErrorMessages.Describe(ex)));
        }
        _host.RefreshPlayers();
        return isDone;
    }
}

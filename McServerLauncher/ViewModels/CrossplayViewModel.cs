using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.ViewModels;

/// <summary>What a server's crossplay needs from the server it belongs to.</summary>
/// <param name="Name">The server's name, which its Bedrock tunnel is called after.</param>
/// <param name="IsRunning">Whether a change now has to wait for a restart.</param>
/// <param name="Say">Writes a line in the server's console.</param>
/// <param name="Save">The config changed and has to be written down.</param>
/// <param name="ReloadMods">The jars on disk may have changed.</param>
internal sealed record CrossplayHost(
    Func<string> Name,
    Func<bool> IsRunning,
    Action<string> Say,
    Action Save,
    Action ReloadMods);

/// <summary>
/// What lets other players than this server's own kind in: Geyser, its Bedrock tunnel and address,
/// and the plugins that let other versions join.
/// </summary>
public sealed partial class CrossplayViewModel : ObservableObject
{
    private readonly CrossplayHost _host;
    private readonly PlayitApiService _playitApi;
    private readonly MultiVersionService _multiVersion = new();
    private readonly HydraulicService _hydraulic = new();
    private readonly CrossplayService _crossplay = new();

    internal CrossplayViewModel(ServerConfig config, PlayitApiService playitApi, CrossplayHost host)
    {
        Config = config;
        _playitApi = playitApi;
        _host = host;
    }

    private ServerConfig Config { get; }

    /// <summary>
    /// The Bedrock ports the other servers have already been given.
    /// </summary>
    /// <remarks>
    /// Supplied by <c>MainViewModel</c>, which is the only thing that knows the other servers exist.
    /// It matters because the free-port search asks the operating system which UDP ports are
    /// <em>bound right now</em>: set crossplay up on two stopped servers and both are handed 19132,
    /// and the collision only shows up later as the second Geyser failing to bind.
    /// </remarks>
    public Func<IEnumerable<int>>? BedrockPortsInUse { get; set; }

    /// <summary>Raises the change of one property: the config's effects table says which.</summary>
    internal void Announce(string name) => OnPropertyChanged(name);

    /// <summary>Puts right a Geyser config the app wrote before it knew better; what it changed, or null.</summary>
    internal string? RepairConfig() => _crossplay.RepairConfig(Config);

    /// <summary>The Bedrock host and port, shown separately. Null when there is no Bedrock tunnel.</summary>
    [ObservableProperty]
    private string? _bedrockHost;

    [ObservableProperty]
    private string? _bedrockPortText;

    /// <summary>True once there is a public Bedrock address worth showing.</summary>
    public bool HasBedrockAddress => !string.IsNullOrEmpty(BedrockHost);

    partial void OnBedrockHostChanged(string? value) => OnPropertyChanged(nameof(HasBedrockAddress));

    /// <summary>How far along the Bedrock address is. Drives the explanation under the panel.</summary>
    [ObservableProperty]
    private BedrockAddressState _bedrockState = BedrockAddressState.Waiting;

    partial void OnBedrockStateChanged(BedrockAddressState value) =>
        OnPropertyChanged(nameof(BedrockStateText));

    /// <summary>
    /// Whether to show the Bedrock panel at all: the user asked for crossplay.
    /// </summary>
    /// <remarks>
    /// Deliberately <em>not</em> "we successfully looked a tunnel up", which is what the panel used
    /// to be tied to. Everything the user needs in the first minute — the local port, and the fact
    /// that the app is still waiting on playit — is knowable before any lookup succeeds, and hiding
    /// the whole block until one did is what made a working server look like a broken one.
    /// <para>
    /// Announced through <see cref="ServerConfigEffects"/> when the config's own flag changes, which
    /// is why this panel no longer has a hand-written refresh of its own.
    /// </para>
    /// </remarks>
    public bool IsCrossplayOn => Config.CrossplayEnabled;

    /// <summary>The local UDP port Geyser listens on. Known from the moment crossplay is set up.</summary>
    public string BedrockLocalPortText =>
        Config.BedrockPort > 0 ? Config.BedrockPort.ToString() : "—";

    /// <summary>One line saying what is happening, so the panel is never blank without a reason.</summary>
    public string BedrockStateText => Localizer.Get(BedrockAddressStates.KeyFor(BedrockState));

    /// <summary>Installs Hydraulic and Fabric API, so Bedrock players see what the mods add.</summary>
    /// <remarks>
    /// The flag is only set once the install has actually succeeded. A server remembering it has
    /// this when the download failed would leave Bedrock players staring at invisible blocks with
    /// the app insisting it was handled.
    /// </remarks>
    public async Task SetUpBedrockModContentAsync()
    {
        if (!HydraulicService.CanEnable(Config.Type))
        {
            _host.Say(Localizer.Format("Msg_HydraulicUnsupportedFmt", Config.Type));
            return;
        }

        try
        {
            await _hydraulic.InstallAsync(Config, new Progress<string>(_host.Say));

            Config.BedrockModContentEnabled = true;
            _host.Save();
        }
        catch (Exception ex)
        {
            // Persisted like the success path. Recording the failure only in memory meant the app
            // offered to install it again next time while servers.json still claimed it was there.
            Config.BedrockModContentEnabled = false;
            _host.Save();
            _host.Say(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
        }
        finally
        {
            // Failed or not: an install that fails halfway can already have replaced one jar.
            ServerViewModel.RunOnUi(_host.ReloadMods);
        }
    }

    /// <summary>Installs ViaVersion and ViaBackwards, so other Minecraft versions can join.</summary>
    /// <remarks>
    /// Nothing to configure and no tunnel involved: both plugins work as installed. The flag is
    /// only set once the install has actually succeeded — a server remembering it has them when
    /// the download failed would turn players away and show no reason for it.
    /// </remarks>
    public async Task SetUpMultiVersionAsync()
    {
        if (!MultiVersionService.CanEnable(Config.Type))
        {
            _host.Say(Localizer.Format("Msg_MultiVersionUnsupportedFmt", Config.Type));
            return;
        }

        try
        {
            await _multiVersion.InstallAsync(Config, new Progress<string>(_host.Say));

            Config.MultiVersionEnabled = true;
            _host.Save();
        }
        catch (Exception ex)
        {
            // Same as above: the failure has to survive the run that produced it.
            Config.MultiVersionEnabled = false;   // it did not happen; do not claim that it did
            _host.Save();
            _host.Say(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
        }
        finally
        {
            // Same reason as crossplay: the panel read the folder before these jars existed — and
            // ViaVersion can be in place even when ViaBackwards failed.
            ServerViewModel.RunOnUi(_host.ReloadMods);
        }
    }

    /// <summary>
    /// Installs Geyser and Floodgate, creates the Bedrock tunnel and points Geyser at it.
    /// </summary>
    /// <remarks>
    /// The order matters. The tunnel has to exist before the config is written, because the one
    /// value Geyser cannot work out for itself is the tunnel's public port — and writing the config
    /// first would leave it advertising the wrong one until something happened to rewrite it.
    /// </remarks>
    public async Task SetUpCrossplayAsync(string? playitKey)
    {
        if (!CrossplayService.CanEnable(Config.Type))
        {
            _host.Say(Localizer.Format("Msg_CrossplayUnsupportedFmt", Config.Type));
            return;
        }

        var log = new Progress<string>(_host.Say);

        // Whether this server already had a port written down before today. If it did, a tunnel
        // sitting on it is ours no matter what it is called — which is what keeps renaming the
        // server from making the app treat its own tunnel as a stranger's.
        var portWasAlreadyOurs = Config.BedrockPort > 0;

        try
        {
            if (Config.BedrockPort <= 0)
                Config.BedrockPort = await PickBedrockPortAsync(log);

            // Saved here, not at the end. Everything below can throw — a download, playit's API —
            // and a port that was chosen but never written down is worse than one never chosen: a
            // tunnel may already exist on it while servers.json still says 0, so the next crossplay
            // server is handed the same port and adopts this one's tunnel.
            _host.Save();

            await _crossplay.InstallAsync(Config, log);

            // Set as soon as Geyser is installed, before the tunnel — deliberately unlike
            // BedrockModContentEnabled and MultiVersionEnabled, which are only set once everything
            // succeeded. There the flag means "this is done"; here it means "the user wants this,
            // so keep repairing and refreshing it at every start". Leaving it false when the tunnel
            // step fails made RefreshBedrockAddressAsync return on its first line for the rest of
            // that run and every run afterwards, with no way back except switching crossplay off
            // and on again — which is exactly the "it never appears" report.
            Config.CrossplayEnabled = true;
            _host.Save();

            int? publicPort = null;
            if (!Config.BedrockNetherNet && Config.PlayitEnabled)
                _host.Say(Localizer.Get("Msg_NetherNetOff"));
            else if (Config.PlayitEnabled && !string.IsNullOrEmpty(playitKey))
            {
                // A tunnel that cannot be made (no free port) must not leave Geyser half set up.
                try { publicPort = await EnsureBedrockTunnelAsync(playitKey!, portWasAlreadyOurs); }
                catch (UserFacingException ex)
                {
                    _host.Say(Localizer.Format("Msg_TunnelCreateError", ErrorMessages.Describe(ex)));
                }
            }
            else
                _host.Say(Localizer.Get("Msg_CrossplayNoTunnel"));

            _crossplay.WriteConfig(Config, publicPort);

            _host.Say(Localizer.Get("Msg_CrossplayReady"));
            _host.Save();

            // The tunnel was created seconds ago and playit usually has not published its domain
            // and public port yet, so one lookup here almost always comes back empty. Waiting for
            // the ordinary refresh would mean up to 30 seconds of blank panel — five minutes with
            // the window in the tray — during the one minute the user is actually watching.
            _ = PollForBedrockAddressAsync();
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
        }
        finally
        {
            // Geyser and Floodgate are mods like any other, and the Mods tab listed the folder
            // before they existed. Failed or not: a new Geyser can be in place, and the old one
            // gone, when Floodgate is what failed.
            ServerViewModel.RunOnUi(_host.ReloadMods);
        }
    }

    /// <summary>A local UDP port for Geyser, avoiding this app's servers and the playit account.</summary>
    private async Task<int> PickBedrockPortAsync(IProgress<string> log)
    {
        IReadOnlyCollection<int>? accountPorts = null;
        if (Config.PlayitEnabled)
        {
            try { accountPorts = await _playitApi.GetUdpTunnelPortsAsync(); }
            catch { /* reported below, the same as not being able to ask */ }

            if (accountPorts is null) _host.Say(Localizer.Get("Msg_TunnelPortsUnknown"));
        }

        return _crossplay.PickBedrockPort(
            BedrockPortsInUse?.Invoke() ?? Array.Empty<int>(),
            accountPorts ?? Array.Empty<int>(),
            log);
    }

    /// <summary>
    /// Looks the address up a few times with a growing wait, then leaves it to the ordinary refresh.
    /// </summary>
    private async Task PollForBedrockAddressAsync()
    {
        foreach (var seconds in AddressRetry.DelaysSeconds)
        {
            if (BedrockState == BedrockAddressState.Ready) return;
            await Task.Delay(TimeSpan.FromSeconds(seconds));

            // fresh: the shared list is cached for 25 seconds, so without this three of these five
            // attempts never left the machine — they were handed back the empty list the first one
            // stored, from before playit had published anything.
            await RefreshBedrockAddressAsync(fresh: true);
        }
    }

    /// <summary>The name this server's Bedrock tunnel is created under, and recognised by.</summary>
    private string BedrockTunnelName => _host.Name() + " (Bedrock)";

    /// <summary>
    /// Creates the Bedrock (UDP) tunnel if it isn't there, and returns its public port.
    /// </summary>
    /// <remarks>
    /// The result of the create matters, which is why it is no longer discarded. Playit's API does
    /// not fail when a tunnel already occupies the port — it reports that one already exists, and
    /// the old code took that as success and went on to read <em>that</em> tunnel's public port and
    /// advertise it as this server's. When the tunnel belonged to another server, both ended up
    /// pointing players at one address, and the second one to be set up appeared to work until
    /// somebody tried to join.
    /// </remarks>
    private async Task<int?> EnsureBedrockTunnelAsync(string playitKey, bool portWasAlreadyOurs)
    {
        var log = new Progress<string>(_host.Say);

        // Two attempts, not a loop: if the port picked to get away from a foreign tunnel is also
        // taken, something is wrong that another round will not fix.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            _host.Say(Localizer.Format("Msg_CrossplayTunnelFmt", Config.BedrockPort));

            var created = await _playitApi.EnsureMinecraftTunnelAsync(
                playitKey, BedrockTunnelName, Config.BedrockPort,
                TunnelEdition.Bedrock);

            if (created)
            {
                _host.Say(Localizer.Get("Msg_TunnelCreated"));
                break;
            }

            var existing = await FindBedrockTunnelAsync();
            if (existing is null || IsOurBedrockTunnel(existing, portWasAlreadyOurs && attempt == 0))
            {
                _host.Say(Localizer.Format("Msg_TunnelExists", Config.BedrockPort));
                break;
            }

            if (attempt > 0)
            {
                _host.Say(Localizer.Format("Msg_TunnelForeignFmt",
                    Config.BedrockPort, existing.Name));
                break;
            }

            _host.Say(Localizer.Format("Msg_TunnelForeignMovingFmt",
                Config.BedrockPort, existing.Name));
            Config.BedrockPort = await PickBedrockPortAsync(log);
            _host.Save();
        }

        var tunnel = await FindBedrockTunnelAsync();
        return tunnel?.PublicPort > 0 ? tunnel.PublicPort : null;
    }

    /// <summary>
    /// Whether a tunnel on this server's Bedrock port is the one this server created.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two ways to say yes, and the first is the reliable one. <paramref name="portIsOnRecord"/>
    /// means this server already had that port written in servers.json before today, so whatever is
    /// on it now got there for this server — no matter what it is called. That covers the case the
    /// name check gets wrong: rename the server and its own tunnel, created under the old name,
    /// would otherwise look like a stranger's.
    /// </para>
    /// <para>
    /// The name is the fallback, because playit's API offers nothing better: a tunnel carries no
    /// reference to what made it, and the name is the one thing this app writes deterministically.
    /// Renaming the tunnel on playit's own site does defeat it, and the cost of that is one spare
    /// tunnel on a different port rather than two servers advertising one address — the safer of
    /// the two ways to be wrong.
    /// </para>
    /// </remarks>
    private bool IsOurBedrockTunnel(PlayitTunnel tunnel, bool portIsOnRecord) =>
        portIsOnRecord || string.Equals(tunnel.Name, BedrockTunnelName, StringComparison.Ordinal);

    /// <summary>The server's Bedrock tunnel, matched on both the local port and the protocol.</summary>
    /// <remarks>
    /// On protocol too, not just the port: a crossplay server has two tunnels, and matching on the
    /// number alone would pick the Java one whenever the two local ports happened to coincide.
    /// </remarks>
    private Task<PlayitTunnel?> FindBedrockTunnelAsync(bool fresh = false) =>
        _playitApi.GetTunnelAsync(Config.BedrockPort, udp: true, fresh);

    /// <summary>
    /// Refreshes the Bedrock address, and re-points Geyser if the tunnel's public port has moved.
    /// </summary>
    /// <remarks>
    /// The re-pointing is the reason crossplay is a remembered setting rather than a one-off
    /// action. If the tunnel is ever reassigned a different public port, a config written once and
    /// never revisited would keep advertising the old one, and the server would simply stop being
    /// joinable from Bedrock with nothing to explain why.
    /// </remarks>
    /// <param name="fresh">Skips the shared tunnel cache; used by the burst after a tunnel is made.</param>
    internal async Task RefreshBedrockAddressAsync(bool fresh = false)
    {
        if (!Config.CrossplayEnabled || Config.BedrockPort <= 0) return;

        // Without a tunnel there is nothing to look up, and no amount of polling will change that.
        // Said once, as a state, instead of returning empty-handed every 30 seconds for ever.
        if (!Config.PlayitEnabled)
        {
            ServerViewModel.RunOnUi(() => BedrockState = BedrockAddressState.LocalOnly);
            return;
        }

        try
        {
            var tunnels = await _playitApi.TryGetTunnelsAsync(fresh);
            if (TunnelAddressSync.Bedrock(tunnels, Config.BedrockPort) is not { } found)
            {
                // Could not ask: what is on screen stays, but it no longer stays silently.
                ServerViewModel.RunOnUi(() => BedrockState = BedrockAddressState.Failed);
                return;
            }

            // Cleared when there is no tunnel, not left as it was. After the port moved, what was left
            // was the old port's address — another server's tunnel — and the two cards showed one address.
            ServerViewModel.RunOnUi(() =>
            {
                BedrockHost = found.Host;
                BedrockPortText = found.PublicPort;
                BedrockState = found.State;
            });

            if (found.State != BedrockAddressState.Ready) return;

            // NetherNet: nothing to broadcast, and the token is what Geyser needs. Somebody's own
            // nxs setup is left alone unless this server asked the app for it.
            var tunnel = PlayitApiService.Match(tunnels!, Config.BedrockPort, udp: true);
            if (tunnel is { IsNetherNet: true })
            {
                if (Config.BedrockNetherNet) await ConfigureNetherNetAsync(tunnel.Id);
            }
            else
                _crossplay.WriteConfig(Config, int.Parse(found.PublicPort, CultureInfo.InvariantCulture));
        }
        catch
        {
            // Best-effort, like the Java address: a failed lookup keeps whatever was shown — but it
            // no longer keeps it silently. An empty panel that never explains itself is the bug.
            ServerViewModel.RunOnUi(() => BedrockState = BedrockAddressState.Failed);
        }
    }

    /// <summary>The tunnel whose token is already in Geyser's config, so it is asked for once.</summary>
    private string? _netherNetTunnelId;

    private bool _netherNetTokenMissingSaid;

    /// <summary>Writes the tunnel's token into Geyser's config. The token is never shown or logged.</summary>
    private async Task ConfigureNetherNetAsync(string tunnelId)
    {
        if (_netherNetTunnelId == tunnelId)
        {
            _crossplay.WriteConfig(Config, null);
            return;
        }

        if (await _playitApi.TryGetNetherNetTokenAsync(tunnelId) is not { } token)
        {
            if (!_netherNetTokenMissingSaid) _host.Say(Localizer.Get("Msg_NetherNetNoToken"));
            _netherNetTokenMissingSaid = true;
            return;
        }

        // Switched off while Playit was answering.
        if (!Config.BedrockNetherNet) return;

        _crossplay.WriteConfig(Config, null, token);
        _netherNetTunnelId = tunnelId;
        _netherNetTokenMissingSaid = false;
        _host.Say(Localizer.Get("Msg_NetherNetReady"));
        if (_host.IsRunning()) _host.Say(Localizer.Get("Msg_BedrockRestartToApply"));
    }

    /// <summary>
    /// Applies the NetherNet switch of a server that already has crossplay: creates the tunnel and
    /// configures Geyser, or puts Geyser back on its own signalling.
    /// </summary>
    public async Task ApplyNetherNetAsync(string? playitKey)
    {
        try
        {
            _netherNetTunnelId = null;
            _netherNetTokenMissingSaid = false;
            if (!Config.BedrockNetherNet)
            {
                _crossplay.ClearNetherNet(Config);
                if (_host.IsRunning()) _host.Say(Localizer.Get("Msg_BedrockRestartToApply"));
            }
            else if (!string.IsNullOrEmpty(playitKey))
            {
                await CreateBedrockTunnelAsync(playitKey);
                _ = PollForNetherNetAsync();
                return;
            }
            else
                _host.Say(Localizer.Get("Msg_CrossplayNoTunnel"));

            await RefreshBedrockAddressAsync(fresh: true);
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
        }
    }

    /// <summary>Waits for Playit to publish a tunnel just made; the panel may already say Ready.</summary>
    private async Task PollForNetherNetAsync()
    {
        foreach (var seconds in AddressRetry.DelaysSeconds)
        {
            if (_netherNetTunnelId is not null || !Config.BedrockNetherNet) return;
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            await RefreshBedrockAddressAsync(fresh: true);
        }
    }

    /// <summary>Copies the Bedrock host. The port is shown beside it, and typed separately.</summary>
    [RelayCommand]
    private async Task CopyBedrockAddress()
    {
        if (string.IsNullOrEmpty(BedrockHost)) return;
        if (AppWindows.Main?.Clipboard is { } cb)
            await cb.SetTextAsync(BedrockHost!);
    }

    /// <summary>
    /// Creates the Bedrock tunnel of a crossplay server that has none (the tunnels screen offers it).
    /// </summary>
    /// <remarks>
    /// The port is on record by definition — it comes from this server's own config — so a tunnel
    /// already sitting on it is taken to be ours, which is what the setup flow assumes too.
    /// </remarks>
    public async Task CreateBedrockTunnelAsync(string playitKey)
    {
        if (!Config.CrossplayEnabled || !Config.BedrockNetherNet || Config.BedrockPort <= 0) return;

        try
        {
            await EnsureBedrockTunnelAsync(playitKey, portWasAlreadyOurs: true);
            await RefreshBedrockAddressAsync();
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_TunnelCreateError", ErrorMessages.Describe(ex)));
        }
    }

    /// <summary>
    /// Moves this server's Bedrock port to a free one: when it shares its port with another server,
    /// only one of the two can be reached and the other looks broken for no visible reason.
    /// </summary>
    /// <param name="playitKey">
    /// A key that may create tunnels, or null when the only one available can only read. Then the
    /// console says exactly which tunnel to make on playit.gg instead of failing quietly.
    /// </param>
    /// <remarks>
    /// The port picked avoids the other servers' Bedrock ports, the UDP tunnels already on the
    /// account and whatever is bound right now — the same search a new crossplay server gets — so
    /// moving cannot land on another collision.
    /// </remarks>
    public async Task MoveBedrockPortAsync(string? playitKey)
    {
        if (!Config.CrossplayEnabled) return;

        var log = new Progress<string>(_host.Say);
        var old = CrossplayService.EffectiveBedrockPort(Config) ?? CrossplayService.DefaultBedrockPort;

        try
        {
            var next = await PickBedrockPortAsync(log);
            if (next == old)
            {
                _host.Say(Localizer.Format("Msg_BedrockAlreadyFreeFmt", old));
                return;
            }

            // Written down first, as in the setup: a port chosen but not saved is the one the next
            // server would be handed as free.
            Config.BedrockPort = next;   // the config announces it; the panel follows
            _host.Save();
            _crossplay.WriteConfig(Config, null);
            _host.Say(Localizer.Format("Msg_BedrockMovedFmt", old, next));

            if (Config.BedrockNetherNet && Config.PlayitEnabled && !string.IsNullOrEmpty(playitKey))
            {
                var publicPort = await EnsureBedrockTunnelAsync(playitKey, portWasAlreadyOurs: false);
                _crossplay.WriteConfig(Config, publicPort);
            }
            else if (Config.BedrockNetherNet && Config.PlayitEnabled)
            {
                _host.Say(Localizer.Format("Msg_BedrockNeedTunnelFmt", next));
            }

            // Geyser reads its port when it starts; a running server keeps the old one until then.
            if (_host.IsRunning()) _host.Say(Localizer.Get("Msg_BedrockRestartToApply"));

            await RefreshBedrockAddressAsync();
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_BedrockMoveFailedFmt",
                ErrorMessages.Describe(ex)));
        }
    }
}

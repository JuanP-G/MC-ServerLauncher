using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What <see cref="BedrockUpdateViewModel"/> needs of its server.</summary>
/// <param name="IsRunning">Whether its process is up.</param>
/// <param name="CanStart">Whether it is stopped with nothing else at its files.</param>
/// <param name="AskOnline">Asks the running server how many are on; null when it does not say.</param>
/// <param name="SetConverting">Keeps the server from starting while its files are being replaced.</param>
/// <param name="TellPlayers">Writes to everybody in the game.</param>
/// <param name="StopAsync">Stops it the normal way.</param>
/// <param name="StartAsync">Starts it.</param>
/// <param name="BackUpAsync">Copies the world; gives the file, or null when there is no world yet.</param>
/// <param name="RestoreAsync">Puts a copy of the world back.</param>
/// <param name="Say">Writes a line of the app's in the server's console.</param>
/// <param name="Save">The configuration changed.</param>
internal sealed record BedrockUpdateHost(
    Func<bool> IsRunning,
    Func<bool> CanStart,
    Func<Task<int?>> AskOnline,
    Action<bool> SetConverting,
    Action<string> TellPlayers,
    Func<Task> StopAsync,
    Func<Task> StartAsync,
    Func<Task<string?>> BackUpAsync,
    Func<string, Task> RestoreAsync,
    Action<string> Say,
    Action Save);

/// <summary>
/// Keeps a Bedrock server on the version its players have: looks for a new one, puts it in, and goes
/// back to the one before.
/// </summary>
/// <remarks>
/// <para>
/// Phones and consoles update themselves and only join a server of their own version, so this one
/// matters more than for any other type. Everything slow happens before the server is touched: the
/// build is downloaded and checked while people go on playing, and only then is it stopped, the world
/// copied and the files changed.
/// </para>
/// <para>
/// By itself it only acts with nobody on, and a server that does not answer how many are on counts as
/// one with people on it.
/// </para>
/// </remarks>
public sealed partial class BedrockUpdateViewModel : ObservableObject
{
    /// <summary>How long an answer about the newest build is good for.</summary>
    internal static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

    private readonly ServerConfig _config;
    private readonly BedrockUpdateHost _host;
    private readonly BedrockReleases _releases;
    private readonly BedrockInstall _install;
    private DateTime? _checkedAt;
    private string? _dismissed;

    /// <summary>The build that did not go in by itself, which is left to the button from then on.</summary>
    private string? _failed;

    /// <summary>The build that is downloaded and waiting for the server to be empty.</summary>
    private BedrockRelease? _prepared;

    /// <summary>The newest build of the channel being looked at, or null until it is known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(ShowNotice), nameof(NoticeText), nameof(CanRepair))]
    private BedrockRelease? _latest;

    /// <summary>True from the first byte downloaded until the server is back as it was.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNotice), nameof(CanRepair))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    private bool _isBusy;

    /// <summary>What it is doing, or how the last thing ended.</summary>
    [ObservableProperty]
    private string _status = string.Empty;

    /// <summary>What went wrong the last time, or null.</summary>
    [ObservableProperty]
    private string? _problem;

    internal BedrockUpdateViewModel(ServerConfig config, BedrockUpdateHost host,
        BedrockReleases? releases = null, BedrockInstall? install = null)
    {
        _config = config;
        _host = host;
        _releases = releases ?? new BedrockReleases();
        _install = install ?? new BedrockInstall();
    }

    /// <summary>The pause between telling the players and stopping. None in the tests.</summary>
    internal TimeSpan Warning { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How long the server has, once stopped, to be known as stopped by everybody.</summary>
    internal TimeSpan Settling { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Whether the newest build is one to move to. Another channel's only if it is not older: a world does
    /// not open in a version before the one that last saved it.
    /// </summary>
    /// <remarks>
    /// Nothing is offered while the installed version is not known: a folder taken over can hold a Preview,
    /// and putting an older build on it would leave its world unopenable. Its first start tells.
    /// </remarks>
    public bool HasUpdate => Latest is { } latest && _config.GameVersion.Length > 0 && (BedrockReleases.IsNewer(latest.Version, _config.GameVersion)
        || (latest.Preview != _config.BedrockPreview && latest.Version == _config.GameVersion));

    /// <summary>Whether the server's screen says there is a new version.</summary>
    public bool ShowNotice => HasUpdate && !IsBusy && Latest!.Preview == _config.BedrockPreview
        && _config.BedrockUpdates != BedrockUpdatePolicy.Never && _dismissed != Latest.Version;

    public string NoticeText =>
        Latest is { } latest ? Localizer.Format("BedrockUpdate_NoticeFmt", latest.Version) : string.Empty;

    /// <summary>Whether the build that is installed can still be downloaded, to put its files again.</summary>
    public bool CanRepair => !IsBusy && Latest is { } latest && latest.Version == _config.GameVersion
        && latest.Preview == _config.BedrockPreview;

    /// <summary>The build kept to go back to, or null.</summary>
    internal BedrockPreviousBuild? Previous => BedrockPrevious.Read(_config.FolderPath);

    private bool IsBedrock => ServerTypeCatalog.IsBedrock(_config.Type);

    [RelayCommand]
    private void DismissNotice()
    {
        _dismissed = Latest?.Version;
        OnPropertyChanged(nameof(ShowNotice));
    }

    /// <summary>
    /// Looks for the newest build of the server's channel if it is time, and with automatic updates on
    /// puts it in when nobody is playing. Called on a slow clock.
    /// </summary>
    internal async Task TickAsync(DateTime now)
    {
        if (!IsBedrock || IsBusy || _config.BedrockUpdates == BedrockUpdatePolicy.Never) return;
        if (_checkedAt is null || now - _checkedAt >= CheckEvery || Latest?.Preview != _config.BedrockPreview)
        {
            _checkedAt = now;
            try
            {
                Latest = await _releases.GetLatestAsync(_config.BedrockPreview);
            }
            catch (Exception ex)
            {
                // Nobody asked: said in the version page when somebody does.
                Safe.Note("Bedrock", "the newest build could not be looked up", ex);
                return;
            }
        }
        if (_config.BedrockUpdates != BedrockUpdatePolicy.Automatic || !HasUpdate || IsBusy) return;

        // Once is enough: whatever stopped it is likely there in ten minutes too, and each try is a
        // download, a stop and one more copy of the world.
        var version = Latest!.Version;
        if (_failed == version) return;
        await UpdateAsync(unattended: true);
        if (Problem is not null) _failed = version;
    }

    /// <summary>Asks for the newest build of a channel, for the version page.</summary>
    internal async Task CheckAsync(bool preview)
    {
        Problem = null;
        Status = Localizer.Get("BedrockUpdate_Checking");
        try
        {
            Latest = await _releases.GetLatestAsync(preview);
            _checkedAt = DateTime.UtcNow;
            Status = string.Empty;
        }
        catch (Exception ex)
        {
            Status = string.Empty;
            Problem = ErrorMessages.Describe(ex);
        }
    }

    /// <summary>The button.</summary>
    [RelayCommand(CanExecute = nameof(IsFree))]
    private Task UpdateAsync() => UpdateAsync(unattended: false);

    private bool IsFree => !IsBusy;

    private Task UpdateAsync(bool unattended) => WorkAsync(async () =>
    {
        if (Latest is not { } release || !HasUpdate) return;
        if (unattended && !await IsEmptyAsync()) return;

        var folder = _config.FolderPath;
        if (_prepared != release || !BedrockInstall.IsPrepared(folder))
        {
            _prepared = null;
            await _install.PrepareAsync(release, folder, new Progress<string>(Report));
            _prepared = release;
        }
        // The download takes a while, and somebody can have come in. It is kept for the next time.
        if (unattended && !await IsEmptyAsync()) return;

        await WithServerStoppedAsync(async () =>
        {
            Report(Localizer.Get("BedrockUpdate_BackingUp"));
            var backup = await _host.BackUpAsync();
            if (backup is null && BedrockWorlds.MayHaveOne(_config))
                throw new UserFacingException(Localizer.Get("BedrockUpdate_NoBackup"));
            Report(Localizer.Format("BedrockUpdate_InstallingFmt", release.Version));
            var replaced = new BedrockPreviousBuild(_config.GameVersion, _config.BedrockPreview,
                backup is null ? null : Path.GetFileName(backup));
            // Used up however it ends: undoing it leaves the prepared build without what was moved.
            _prepared = null;
            try
            {
                await Task.Run(() => _install.Update(folder, replaced));
            }
            finally
            {
                BedrockInstall.Discard(folder);
            }
            NowIs(release.Version, release.Preview);
        });
        Report(Localizer.Format("BedrockUpdate_DoneFmt", release.Version));
    });

    /// <summary>Goes back to the build before the last update, and to the world as it was then.</summary>
    internal Task GoBackAsync() => WorkAsync(async () =>
    {
        if (Previous is not { } previous) return;
        var backup = previous.Backup is null ? null : Path.Combine(_config.FolderPath, "backups", previous.Backup);
        if (backup is not null && !File.Exists(backup))
            throw new UserFacingException(Localizer.Get("BedrockUpdate_BackupGone"));
        // There was no world to copy then, so the one there is now was made by the newer build.
        if (backup is null && BedrockWorlds.MayHaveOne(_config))
            throw new UserFacingException(Localizer.Get("BedrockUpdate_WorldIsNewer"));

        await WithServerStoppedAsync(async () =>
        {
            // The world first: the newer build opens an older world, and not the other way round.
            if (backup is not null) await _host.RestoreAsync(backup);
            Report(Localizer.Format("BedrockUpdate_InstallingFmt", previous.Version));
            await Task.Run(() => BedrockPrevious.GoBack(_config.FolderPath));
            // Left on automatic it would come straight back to the version being left.
            if (_config.BedrockUpdates == BedrockUpdatePolicy.Automatic)
                _config.BedrockUpdates = BedrockUpdatePolicy.Notify;
            NowIs(previous.Version, previous.Preview);
        });
        Report(Localizer.Format("BedrockUpdate_DoneFmt", previous.Version));
    });

    /// <summary>Downloads the files of the build that is installed and puts them again.</summary>
    internal Task RepairAsync() => WorkAsync(async () =>
    {
        if (!CanRepairNow(out var release)) return;
        var folder = _config.FolderPath;
        _prepared = null;
        await _install.PrepareAsync(release, folder, new Progress<string>(Report));
        try
        {
            await WithServerStoppedAsync(() => Task.Run(() => _install.PutAgain(folder)));
        }
        finally
        {
            BedrockInstall.Discard(folder);
        }
        Report(Localizer.Get("BedrockUpdate_Repaired"));
    });

    private bool CanRepairNow(out BedrockRelease release)
    {
        release = Latest!;
        return Latest is not null && Latest.Version == _config.GameVersion && Latest.Preview == _config.BedrockPreview;
    }

    /// <summary>Whether nobody would be thrown out. Not knowing counts as somebody.</summary>
    private async Task<bool> IsEmptyAsync() =>
        _host.IsRunning() ? await _host.AskOnline() == 0 : _host.CanStart();

    /// <summary>
    /// Does <paramref name="work"/> with the server stopped and kept from starting, and leaves it running
    /// if it was, however the work ended.
    /// </summary>
    private async Task WithServerStoppedAsync(Func<Task> work)
    {
        var wasRunning = _host.IsRunning();
        if (wasRunning && await _host.AskOnline() != 0)
        {
            _host.TellPlayers(Localizer.Get("BedrockUpdate_TellPlayers"));
            await Task.Delay(Warning);
        }
        try
        {
            if (wasRunning)
            {
                Report(Localizer.Get("BedrockUpdate_Stopping"));
                await _host.StopAsync();
            }
            // It would not stop, or something else has its files.
            if (!await IsFreeAsync(wasRunning ? Settling : TimeSpan.Zero))
                throw new UserFacingException(Localizer.Get("BedrockUpdate_NotStopped"));

            _host.SetConverting(true);
            try
            {
                await work();
            }
            finally
            {
                _host.SetConverting(false);
            }
        }
        finally
        {
            if (wasRunning && !_host.IsRunning()) await _host.StartAsync();
        }
    }

    /// <summary>Whether the server can be worked on, giving it <paramref name="patience"/> to get there.</summary>
    /// <remarks>The process ends before the screen hears of it, and it is the screen that says it can start.</remarks>
    private async Task<bool> IsFreeAsync(TimeSpan patience)
    {
        var until = DateTime.UtcNow + patience;
        while (_host.IsRunning() || !_host.CanStart())
        {
            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(50);
        }
        return true;
    }

    private void NowIs(string version, bool preview)
    {
        _config.GameVersion = version;
        _config.BedrockPreview = preview;
        _config.BedrockProtocol = 0;   // another build speaks another; its first start tells
        _host.Save();
    }

    private void Report(string text)
    {
        Status = text;
        _host.Say(text);
    }

    private async Task WorkAsync(Func<Task> work)
    {
        if (IsBusy) return;
        IsBusy = true;
        Problem = null;
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            Status = string.Empty;
            Problem = ErrorMessages.Describe(ex);
            _host.Say(Localizer.Format("Msg_ErrorFmt", Problem));
        }
        finally
        {
            IsBusy = false;
            VersionChanged();
        }
    }

    /// <summary>Follows a change of what to do about updates.</summary>
    internal void PolicyChanged()
    {
        _failed = null;
        _host.Save();
        OnPropertyChanged(nameof(ShowNotice));
    }

    /// <summary>The server said which version it is.</summary>
    internal void VersionChanged()
    {
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(ShowNotice));
        OnPropertyChanged(nameof(CanRepair));
    }
}

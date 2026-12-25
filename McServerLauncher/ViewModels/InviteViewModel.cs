using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What an invitation needs from the server it is for.</summary>
/// <param name="JavaAddress">The public address for Java, if there is one.</param>
/// <param name="BedrockHost">The public address for Bedrock, if there is one.</param>
/// <param name="BedrockPort">Its port.</param>
/// <param name="BuildPack">Writes the zip of mods for the players at a path.</param>
internal sealed record InviteHost(
    Func<string?> JavaAddress,
    Func<string?> BedrockHost,
    Func<string?> BedrockPort,
    Func<string, CancellationToken, Task<ModpackResult>> BuildPack);

/// <summary>How the zip that goes with an invitation is coming along.</summary>
public enum InvitePackState
{
    /// <summary>Nothing to send: the player installs nothing.</summary>
    None,
    Preparing,
    Ready,
    Failed
}

/// <summary>
/// The page that invites a friend to a server: the message, the mods to send with it and the app to send
/// both with.
/// </summary>
/// <remarks>
/// It takes the place of the tabs while it is open, and knows nothing of where it is drawn: the button
/// that opens it and the page are two views of their own.
/// </remarks>
public sealed partial class InviteViewModel : ObservableObject, IDisposable
{
    /// <summary>What Discord takes from somebody who does not pay (August 2026).</summary>
    internal const long DiscordLimit = 20L * 1024 * 1024;

    /// <summary>What Gmail and most others take in a mail.</summary>
    internal const long MailLimit = 25L * 1024 * 1024;

    private readonly ServerConfig _config;
    private readonly InviteHost _host;
    private CancellationTokenSource? _building;
    private Task _packTask = Task.CompletedTask;

    /// <summary>What the zip was made from, to make it again only when that changes.</summary>
    private string? _packedFrom;

    private long _packBytes;
    private int _packMods;
    private PlayerModsNeed _need;

    internal InviteViewModel(ServerConfig config, InviteHost host)
    {
        _config = config;
        _host = host;
    }

    /// <summary>Opens the messaging apps. A test keeps what it is asked instead.</summary>
    internal InviteSender Sender { get; set; } = new();

    /// <summary>Where the zips are kept while they may still be pasted. A test puts its own.</summary>
    internal string PackFolder { get; set; } = Path.Combine(Path.GetTempPath(), "McServerLauncher-invites");

    // ---------------------------------------------------------------- open and closed

    /// <summary>Whether the page is showing instead of the tabs.</summary>
    [ObservableProperty]
    private bool _isOpen;

    /// <summary>Without an address there is nothing to invite anybody to.</summary>
    public bool CanInvite => Current.HasJava || Current.HasBedrock;

    /// <summary>What the button's tooltip says: what it does, or why it cannot.</summary>
    public string ButtonTip => Localizer.Get(CanInvite ? "Tip_Invite" : "Tip_InviteNoAddress");

    [RelayCommand(CanExecute = nameof(CanInvite))]
    private void Open() => OpenFor(InviteAudience.Anyone);

    /// <summary>Opens the page with the friend's Minecraft already chosen.</summary>
    internal void OpenFor(InviteAudience audience)
    {
        if (!CanInvite) return;
        ForgetSteps();
        _asked = audience;
        IsOpen = true;
        PreparePack();
        AnnounceMessage();
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _preparingFrom = null;
        _building?.Cancel();
    }

    /// <summary>An address appeared, changed or went away.</summary>
    internal void AddressesChanged()
    {
        OnPropertyChanged(nameof(CanInvite));
        OnPropertyChanged(nameof(ButtonTip));
        OpenCommand.NotifyCanExecuteChanged();
        if (!IsOpen) return;
        if (CanInvite) AnnounceMessage();
        else Close();
    }

    // ---------------------------------------------------------------- the message

    private InviteAudience _asked = InviteAudience.Anyone;

    private Invitation Current => new(_host.JavaAddress(), _host.BedrockHost(), _host.BedrockPort(),
        _config.GameVersion ?? "", _config.Type.ToString(), _need);

    /// <summary>Whether there are two ways in, and so a question about the friend.</summary>
    public bool HasBoth => Current.HasBoth;

    public InviteAudience Audience => Current.Settle(_asked);
    public bool IsForJava => Audience == InviteAudience.Java;
    public bool IsForBedrock => Audience == InviteAudience.Bedrock;
    public bool IsForAnyone => Audience == InviteAudience.Anyone;

    /// <summary>The message exactly as it is sent.</summary>
    public string Message => Current.Message(Audience, Guide);

    /// <summary>The page that explains how to join, in the app's language.</summary>
    private static string Guide => AppLinks.JoinGuide(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    /// <summary>Flips with each message, so that the view can fade the new one in.</summary>
    [ObservableProperty]
    private bool _messageTurn;

    /// <summary>Mods cannot be installed on Bedrock, so those players may be left out.</summary>
    public bool WarnsAboutBedrock => !IsForJava && _need != PlayerModsNeed.None;

    [RelayCommand]
    private void ChooseAudience(InviteAudience audience)
    {
        if (audience == _asked) return;
        _asked = audience;
        ForgetSteps();
        AnnounceMessage();
    }

    private void AnnounceMessage()
    {
        MessageTurn = !MessageTurn;
        foreach (var name in (string[])
                 [
                     nameof(HasBoth), nameof(Audience), nameof(IsForJava), nameof(IsForBedrock), nameof(IsForAnyone),
                     nameof(Message), nameof(WarnsAboutBedrock), nameof(ShowPack), nameof(CanUsePack)
                 ])
            OnPropertyChanged(name);
        CopyPackCommand.NotifyCanExecuteChanged();
        SavePackCommand.NotifyCanExecuteChanged();
    }

    // ---------------------------------------------------------------- the mods

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPackPreparing), nameof(IsPackReady), nameof(IsPackFailed), nameof(ShowPack),
        nameof(CanUsePack), nameof(PackDetail))]
    [NotifyCanExecuteChangedFor(nameof(CopyPackCommand), nameof(SavePackCommand))]
    private InvitePackState _packState;

    public bool IsPackPreparing => PackState == InvitePackState.Preparing;
    public bool IsPackReady => PackState == InvitePackState.Ready;
    public bool IsPackFailed => PackState == InvitePackState.Failed;

    /// <summary>The mods matter to this friend: they play Java, or may.</summary>
    public bool ShowPack => PackState != InvitePackState.None && !IsForBedrock;

    public bool CanUsePack => ShowPack && IsPackReady;

    /// <summary>The zip's own name, which the friend sees.</summary>
    public string PackName
    {
        get
        {
            var name = ServerNameRule.Clean(_config.Name);
            return (name.Length == 0 ? "server" : name) + "-mods.zip";
        }
    }

    public string PackDetail => PackState switch
    {
        InvitePackState.Preparing => Localizer.Get("Invite_PackPreparing"),
        InvitePackState.Ready => Localizer.Format("Invite_PackReadyFmt", _packMods, ByteSize.Format(_packBytes)),
        InvitePackState.Failed => Localizer.Get("Invite_PackFailed"),
        _ => ""
    };

    private string PackPath => Path.Combine(PackFolder, _config.Id.ToString(), PackName);

    /// <summary>
    /// Whether a player may have to install something, as far as is known: once the zip has been made,
    /// the jars themselves have said.
    /// </summary>
    internal bool MayNeedMods() =>
        PlayerJars().Count > 0 && !(_packedFrom is not null && _need == PlayerModsNeed.None);

    /// <summary>The jars the zip is made from, or none on a server whose players install nothing.</summary>
    private List<string> PlayerJars()
    {
        if (!ServerTypeCatalog.HasContent(_config.Type) || ServerTypeCatalog.IsPluginBased(_config.Type)) return [];
        try
        {
            var folder = Path.Combine(_config.FolderPath, ServerTypeCatalog.ContentFolder(_config.Type));
            var jars = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.jar") : [];
            return [.. jars.Concat(ClientPack.Jars(_config)).Order(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Makes the zip if there is none, or if the mods are not the ones it was made from.</summary>
    private void PreparePack()
    {
        var jars = PlayerJars();
        if (jars.Count == 0)
        {
            _need = PlayerModsNeed.None;
            _packedFrom = null;
            PackState = InvitePackState.None;
            return;
        }

        var from = Fingerprint(jars);
        if (from == _packedFrom && File.Exists(PackPath)) return;
        if (IsPackPreparing && from == _preparingFrom) return;
        _packTask = BuildPackAsync(from);
    }

    private string? _preparingFrom;

    private string Fingerprint(IEnumerable<string> jars) => string.Join('|', jars
        .Select(j => new FileInfo(j))
        .Select(f => FormattableString.Invariant($"{f.FullName}:{(f.Exists ? f.Length : 0)}:{f.LastWriteTimeUtc.Ticks}"))
        .Append(_config.Name).Append(_config.GameVersion).Append(_config.Type.ToString())
        .Append(CultureInfo.CurrentUICulture.Name));

    private async Task BuildPackAsync(string from)
    {
        _building?.Cancel();
        var building = _building = new CancellationTokenSource();
        var before = _packTask;
        _preparingFrom = from;
        if (_need == PlayerModsNeed.None) _need = PlayerModsNeed.Maybe;
        PackState = InvitePackState.Preparing;
        var path = PackPath;
        try
        {
            await before;   // it may still be writing the same file
            building.Token.ThrowIfCancellationRequested();
            ForgetOldPacks(path);
            var result = await _host.BuildPack(path, building.Token);
            building.Token.ThrowIfCancellationRequested();

            _packBytes = new FileInfo(path).Length;
            _packMods = result.Included.Count;
            _packedFrom = from;
            var changes = _need != result.Need;
            _need = result.Need;
            PackState = _need == PlayerModsNeed.None ? InvitePackState.None : InvitePackState.Ready;
            if (changes) AnnounceMessage();
        }
        catch (OperationCanceledException)
        {
            // Closed, or being made again: whoever cancelled says what shows next. A page that was only
            // closed starts over the next time it opens.
            if (ReferenceEquals(_building, building)) PackState = InvitePackState.None;
        }
        catch (Exception e)
        {
            if (!ReferenceEquals(_building, building)) return;
            Safe.Note("invite", "pack", e);
            PackState = InvitePackState.Failed;
        }
    }

    /// <summary>The server was renamed: its zip under the old name is no use any more.</summary>
    private static void ForgetOldPacks(string path)
    {
        if (Path.GetDirectoryName(path) is not { } folder || !Directory.Exists(folder)) return;
        foreach (var old in Directory.EnumerateFiles(folder, "*-mods.zip").Where(f => f != path)) File.Delete(old);
    }

    [RelayCommand]
    private void RetryPack()
    {
        _packedFrom = null;
        PreparePack();
    }

    [RelayCommand(CanExecute = nameof(CanUsePack))]
    private async Task CopyPack()
    {
        var copied = await Shell.Window.CopyFileAsync(PackPath);
        ShowSteps(Localizer.Get(copied ? "Invite_StepZipCopied" : "Invite_StepCopyFailed"));
    }

    [RelayCommand(CanExecute = nameof(CanUsePack))]
    private async Task SavePack()
    {
        if (await Shell.Dialogs.PickZipDestinationAsync(Localizer.Get("Export_Modpack"), PackName) is not { } to) return;
        try
        {
            await Task.Run(() => File.Copy(PackPath, to, overwrite: true));
            ShowSteps(Localizer.Format("Invite_StepSavedFmt", to));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowSteps(Localizer.Format("Msg_ExportError", ErrorMessages.Describe(e)));
        }
    }

    // ---------------------------------------------------------------- sending

    /// <summary>What to do now, after a button that sends: one or two steps, or none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSteps))]
    private string? _firstStep;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSecondStep))]
    private string? _secondStep;

    public bool HasSteps => FirstStep is not null;
    public bool HasSecondStep => SecondStep is not null;

    /// <summary>Flips with each set of steps, so that the view can bring the new ones in.</summary>
    [ObservableProperty]
    private bool _stepsTurn;

    private void ShowSteps(string first, string? second = null)
    {
        FirstStep = first;
        SecondStep = second;
        StepsTurn = !StepsTurn;
    }

    private void ForgetSteps()
    {
        FirstStep = null;
        SecondStep = null;
    }

    /// <summary>Copies the message, for an app that is not here.</summary>
    [RelayCommand]
    private async Task CopyMessage()
    {
        var copied = await Shell.Window.CopyAsync(Message);
        ShowSteps(Localizer.Get(copied ? "Invite_StepCopied" : "Invite_StepCopyFailed"),
            copied && CanUsePack ? Localizer.Get("Invite_StepZipLater") : null);
    }

    /// <summary>
    /// Opens an app with the invitation. What the app cannot be handed goes to the clipboard first, so
    /// that it is there by the time the app is.
    /// </summary>
    [RelayCommand]
    private async Task Send(InviteChannel channel)
    {
        var (invitation, audience) = (Current, Audience);
        if (IsPackPreparing && !IsForBedrock)
        {
            ShowSteps(Localizer.Get("Invite_StepWaitingZip"));
            await _packTask;
            if (!IsOpen) return;
            invitation = Current;
        }

        var takesText = InviteSender.TakesText(channel);
        var fits = CanUsePack && _packBytes <= LimitOf(channel);
        var copied = takesText
            ? fits && await Shell.Window.CopyFileAsync(PackPath)
            : await Shell.Window.CopyAsync(invitation.Message(audience, Guide));

        if (!Sender.Open(channel, invitation, audience, Guide))
        {
            // Whatever could not be opened, the message can still be pasted somewhere.
            copied = await Shell.Window.CopyAsync(invitation.Message(audience, Guide));
            ShowSteps(Localizer.Get(copied ? "Invite_StepNotOpened" : "Invite_StepCopyFailed"));
            return;
        }

        ShowSteps(FirstStepOf(channel, copied), SecondStepOf(channel, takesText, fits, copied));
    }

    private static long LimitOf(InviteChannel channel) => channel switch
    {
        InviteChannel.Discord => DiscordLimit,
        InviteChannel.Mail => MailLimit,
        _ => long.MaxValue
    };

    private static string FirstStepOf(InviteChannel channel, bool copied) => channel switch
    {
        InviteChannel.WhatsApp => Localizer.Format("Invite_StepOpenedFmt", "WhatsApp"),
        InviteChannel.Telegram => Localizer.Format("Invite_StepOpenedFmt", "Telegram"),
        InviteChannel.Mail => Localizer.Get("Invite_StepMail"),
        _ => Localizer.Get(copied ? "Invite_StepDiscord" : "Invite_StepCopyFailed")
    };

    private string? SecondStepOf(InviteChannel channel, bool takesText, bool fits, bool copied)
    {
        if (!ShowPack) return null;
        if (!IsPackReady) return Localizer.Get("Invite_PackFailed");
        if (!fits)
            return Localizer.Format("Invite_StepTooBigFmt", ByteSize.Format(_packBytes),
                channel == InviteChannel.Mail ? Localizer.Get("Invite_Mail") : "Discord", ByteSize.Format(LimitOf(channel)));
        if (!takesText) return Localizer.Get("Invite_StepZipLater");
        return Localizer.Get(copied ? "Invite_StepPasteZip" : "Invite_StepZipByHand");
    }

    /// <summary>
    /// Stops making the zip. One already made stays in the system's temporary folder: the clipboard only
    /// holds where it is, and somebody may close the app before pasting it.
    /// </summary>
    public void Dispose() => _building?.Cancel();
}

using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>The page that invites a friend: the zip that goes with the message and what each app gets.</summary>
[Collection("avalonia")]   // it swaps Shell.Window
public sealed class InviteViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mcl-invite-" + Guid.NewGuid().ToString("N"));
    private readonly IAppWindow _before;
    private readonly Clipboard _clipboard = new();
    private readonly List<string> _opened = [];
    private string? _java = "aventura.gl.joinmc.link";
    private string? _bedrock;
    private int _built;
    private long _size = 1024;
    private PlayerModsNeed _need = PlayerModsNeed.Needed;
    private TaskCompletionSource? _hold;

    public InviteViewModelTests(AvaloniaFixture ui)
    {
        _ = ui;
        _before = Shell.Window;
        Shell.Window = _clipboard;
        Directory.CreateDirectory(Path.Combine(_folder, "server", "mods"));
    }

    public void Dispose()
    {
        Shell.Window = _before;
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort */ }
    }

    private sealed class Clipboard : IAppWindow
    {
        public bool Busy { get; set; }
        public string? Text { get; private set; }
        public string? File { get; private set; }
        public bool Exists => true;
        public bool IsHidden => false;
        public bool IsInactive => false;

        public Task<bool> CopyAsync(string text)
        {
            if (!Busy) (Text, File) = (text, null);
            return Task.FromResult(!Busy);
        }

        public Task<bool> CopyFileAsync(string path)
        {
            if (!Busy) (Text, File) = (null, path);
            return Task.FromResult(!Busy);
        }
    }

    private void AddMod(string name = "waystones.jar") =>
        File.WriteAllText(Path.Combine(_folder, "server", "mods", name), "jar");

    private InviteViewModel Invite(ServerType type = ServerType.Fabric) =>
        new(new ServerConfig { Name = "Aventura", FolderPath = Path.Combine(_folder, "server"), Type = type, GameVersion = "26.2" },
            new InviteHost(() => _java, () => _bedrock, () => "41234", async (path, ct) =>
            {
                _built++;
                if (_hold is { } hold) await hold.Task.WaitAsync(ct);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var zip = File.Create(path)) zip.SetLength(_size);
                return new ModpackResult(["waystones.jar"], [], true, _need);
            }))
        {
            PackFolder = Path.Combine(_folder, "invites"),
            Sender = new InviteSender { HasApp = _ => true, Launch = a => { _opened.Add(a); return true; } }
        };

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private async Task<InviteViewModel> Ready()
    {
        AddMod();
        var invite = Invite();
        invite.OpenCommand.Execute(null);
        await Until(() => invite.IsPackReady);
        return invite;
    }

    [Fact]
    public void WithoutAnAddressNobodyCanBeInvited()
    {
        _java = null;
        var invite = Invite();
        Assert.False(invite.OpenCommand.CanExecute(null));

        _java = "aventura.gl.joinmc.link";
        invite.AddressesChanged();
        Assert.True(invite.OpenCommand.CanExecute(null));
    }

    [Fact]
    public async Task LosingTheAddressClosesThePage()
    {
        var invite = await Ready();

        _java = null;
        invite.AddressesChanged();

        Assert.False(invite.IsOpen);
    }

    [Fact]
    public void AServerWithoutModsHasNoZip()
    {
        var invite = Invite();
        invite.OpenCommand.Execute(null);

        Assert.False(invite.ShowPack);
        Assert.Equal(0, _built);
        Assert.Contains(Localizer.Get("Invite_MsgModsNone"), invite.Message);
    }

    [Fact]
    public void PluginsAreNothingThePlayerInstalls()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "server", "plugins"));
        File.WriteAllText(Path.Combine(_folder, "server", "plugins", "essentials.jar"), "jar");
        var invite = Invite(ServerType.Paper);
        invite.OpenCommand.Execute(null);

        Assert.False(invite.ShowPack);
        Assert.False(invite.MayNeedMods());
    }

    [Fact]
    public async Task TheMessageAsksForTheModsOnceTheyAreKnownToBeNeeded()
    {
        var invite = await Ready();

        Assert.Contains(Localizer.Get("Invite_MsgModsNeeded"), invite.Message);
        Assert.Equal("Aventura-mods.zip", invite.PackName);
    }

    [Fact]
    public async Task ModsThatStayInTheServerAskNothingOfThePlayer()
    {
        _need = PlayerModsNeed.None;
        AddMod("geyser.jar");
        var invite = Invite();
        invite.OpenCommand.Execute(null);
        await Until(() => invite.PackState == InvitePackState.None);

        Assert.Contains(Localizer.Get("Invite_MsgModsNone"), invite.Message);
        Assert.False(invite.MayNeedMods());
    }

    [Fact]
    public async Task TheZipIsMadeAgainOnlyWhenTheModsChange()
    {
        var invite = await Ready();
        invite.CloseCommand.Execute(null);
        invite.OpenCommand.Execute(null);
        Assert.True(invite.IsPackReady);
        Assert.Equal(1, _built);

        invite.CloseCommand.Execute(null);
        AddMod("comforts.jar");
        invite.OpenCommand.Execute(null);
        await Until(() => invite.IsPackReady && _built == 2);
    }

    [Fact]
    public async Task ClosingHalfwayStopsTheZipAndOpeningStartsItAgain()
    {
        AddMod();
        _hold = new TaskCompletionSource();
        var invite = Invite();
        invite.OpenCommand.Execute(null);
        Assert.True(invite.IsPackPreparing);

        invite.CloseCommand.Execute(null);
        _hold = null;
        invite.OpenCommand.Execute(null);

        await Until(() => invite.IsPackReady);
        Assert.Equal(2, _built);
    }

    [Fact]
    public async Task WhatsAppOpensWithTheMessageAndTheZipIsLeftToPaste()
    {
        var invite = await Ready();

        await invite.SendCommand.ExecuteAsync(InviteChannel.WhatsApp);

        Assert.StartsWith("whatsapp://send?text=", Assert.Single(_opened));
        Assert.EndsWith("Aventura-mods.zip", _clipboard.File);
        Assert.Equal(Localizer.Get("Invite_StepPasteZip"), invite.SecondStep);
    }

    [Fact]
    public async Task DiscordGetsTheMessageToPasteAndTheZipAfterwards()
    {
        var invite = await Ready();

        await invite.SendCommand.ExecuteAsync(InviteChannel.Discord);

        Assert.Equal(invite.Message, _clipboard.Text);
        Assert.Equal(Localizer.Get("Invite_StepZipLater"), invite.SecondStep);
    }

    [Theory]
    [InlineData(InviteChannel.Discord, InviteViewModel.DiscordLimit)]
    [InlineData(InviteChannel.Mail, InviteViewModel.MailLimit)]
    public async Task AZipThatDoesNotFitIsSaidInsteadOfPromised(InviteChannel channel, long limit)
    {
        _size = limit + 1;
        var invite = await Ready();

        await invite.SendCommand.ExecuteAsync(channel);

        Assert.Contains(ByteSize.Format(limit), invite.SecondStep);
        Assert.Null(_clipboard.File);
    }

    [Fact]
    public async Task SendingWhileTheZipIsBeingMadeWaitsForIt()
    {
        AddMod();
        _hold = new TaskCompletionSource();
        var invite = Invite();
        invite.OpenCommand.Execute(null);

        var sending = invite.SendCommand.ExecuteAsync(InviteChannel.Telegram);
        Assert.Empty(_opened);
        Assert.Equal(Localizer.Get("Invite_StepWaitingZip"), invite.FirstStep);

        _hold.SetResult();
        await sending;
        Assert.Single(_opened);
        Assert.NotNull(_clipboard.File);
    }

    [Fact]
    public async Task ABusyClipboardIsSaid()
    {
        var invite = await Ready();
        _clipboard.Busy = true;

        await invite.SendCommand.ExecuteAsync(InviteChannel.WhatsApp);
        Assert.Equal(Localizer.Get("Invite_StepZipByHand"), invite.SecondStep);

        await invite.CopyMessageCommand.ExecuteAsync(null);
        Assert.Equal(Localizer.Get("Invite_StepCopyFailed"), invite.FirstStep);
        Assert.Null(invite.SecondStep);
    }

    [Fact]
    public async Task ABedrockFriendIsWarnedAboutTheModsAndSentNoZip()
    {
        _bedrock = "aventura-bedrock.at.ply.gg";
        var invite = await Ready();
        Assert.True(invite.HasBoth);

        invite.ChooseAudienceCommand.Execute(InviteAudience.Bedrock);
        Assert.False(invite.ShowPack);
        Assert.True(invite.WarnsAboutBedrock);

        await invite.SendCommand.ExecuteAsync(InviteChannel.WhatsApp);
        Assert.Null(_clipboard.File);
        Assert.Null(invite.SecondStep);
    }

    [Fact]
    public async Task ChoosingAnotherFriendTurnsTheMessageAndForgetsTheSteps()
    {
        _bedrock = "aventura-bedrock.at.ply.gg";
        var invite = await Ready();
        await invite.CopyMessageCommand.ExecuteAsync(null);
        var turn = invite.MessageTurn;

        invite.ChooseAudienceCommand.Execute(InviteAudience.Java);

        Assert.NotEqual(turn, invite.MessageTurn);
        Assert.False(invite.HasSteps);
    }

    [Fact]
    public void TheInvitationTakesTheRoomOfTheTabsAndGivesItBack()
    {
        var server = new ServerViewModel(new ServerConfig { Name = "sitio", FolderPath = Path.Combine(_folder, "server") });
        server.Tunnel.TunnelAddress = "aventura.gl.joinmc.link";
        Assert.True(server.ShowingTabs && server.ShowingOverview);

        server.Invite.OpenFor(InviteAudience.Java);
        Assert.False(server.ShowingTabs || server.ShowingOverview || server.ShowingSolutions);

        server.Invite.CloseCommand.Execute(null);
        Assert.True(server.ShowingTabs && server.ShowingOverview);
        server.Dispose();
    }
}

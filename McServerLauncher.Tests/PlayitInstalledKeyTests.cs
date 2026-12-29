using System.Diagnostics;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Reading the installed Playit's key with administrator permission, when the user asks for the names of
/// its tunnels.
/// </summary>
public sealed class PlayitInstalledKeyTests : IDisposable
{
    private const string Key = "0123456789abcdef";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mcl key ");
    private readonly AppSettings _settings = new() { PlayitAgentSecretKey = "app" };
    private readonly AppSettingsService _service;

    public PlayitInstalledKeyTests() => _service = new AppSettingsService(_folder.FullName);

    public void Dispose() => _folder.Delete(recursive: true);

    private Task<bool> Unlock(string? key, string running = "agent", string keysAgent = "agent") =>
        PlayitInstalledKey.UnlockAsync(_settings, _service, running, () => Task.FromResult(key),
            _ => Task.FromResult(keysAgent));

    // --- keeping it ---

    [Fact]
    public async Task ItIsKeptEncryptedAndComesBack()
    {
        Assert.True(await Unlock(Key));

        Assert.DoesNotContain(Key, File.ReadAllText(_service.FilePath));
        var again = new AppSettingsService(_folder.FullName).Load();
        Assert.Equal((Key, "app"), (again.PlayitInstalledSecretKey, again.PlayitAgentSecretKey));
    }

    [Fact]
    public async Task ForgettingItLeavesTheAppsOwnConnection()
    {
        await Unlock(Key);

        PlayitInstalledKey.Forget(_settings, _service);

        // Not even in the backup the settings keep of themselves.
        Assert.All(_folder.GetFiles("settings*"), f =>
            Assert.DoesNotContain("\"PlayitInstalledSecretKey\": \"", File.ReadAllText(f.FullName)));
        var again = new AppSettingsService(_folder.FullName).Load();
        Assert.Equal((true, "app"), (string.IsNullOrEmpty(again.PlayitInstalledSecretKey), again.PlayitAgentSecretKey));
    }

    [Theory]
    [InlineData(null, "agent", "Pa_Unlock_NoKey")]
    [InlineData("", "agent", "Pa_Unlock_NoKey")]
    [InlineData(Key, "another", "Pa_Unlock_OtherAgent")]
    public async Task OneThatIsNoUseIsNotKept(string? key, string keysAgent, string why)
    {
        var said = await Assert.ThrowsAsync<UserFacingException>(() => Unlock(key, keysAgent: keysAgent));

        Assert.Equal(Localizer.Get(why), said.Message);
        Assert.Null(_settings.PlayitInstalledSecretKey);
        Assert.False(File.Exists(_service.FilePath));
    }

    [Fact]
    public async Task WithPlayitOffThereIsNoAgentToCompareItWith()
    {
        await Unlock(Key, running: "");

        Assert.Equal(Key, _settings.PlayitInstalledSecretKey);
    }

    [Fact]
    public async Task OnePlayitRefusesOrTheUserDeclinesIsNotKept()
    {
        await Assert.ThrowsAsync<PlayitApiException>(() => PlayitInstalledKey.UnlockAsync(_settings, _service, "",
            () => Task.FromResult<string?>(Key), _ => throw new PlayitApiException("auth", "InvalidAgentKey")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => PlayitInstalledKey.UnlockAsync(_settings, _service, "",
            () => throw new OperationCanceledException(), _ => Task.FromResult("agent")));

        Assert.Null(_settings.PlayitInstalledSecretKey);
    }

    [Fact]
    public async Task PlayitTakingTooLongIsNotTheUserDeclining()
    {
        await Assert.ThrowsAsync<TimeoutException>(() => PlayitInstalledKey.UnlockAsync(_settings, _service, "",
            () => Task.FromResult<string?>(Key), _ => throw new TaskCanceledException()));

        Assert.Null(_settings.PlayitInstalledSecretKey);
    }

    [Theory]
    [InlineData(true, "agent", "agent", true)]
    [InlineData(false, "agent", "agent", false)]
    [InlineData(false, "agent", "old", true)]
    [InlineData(false, "", "old", false)]   // off: nothing to compare it with
    public async Task ItIsForgottenWhenItIsNoLongerThatAgents(bool refused, string running, string keys, bool stale)
    {
        await Unlock(Key, running: "", keysAgent: keys);
        Assert.Equal(stale, PlayitInstalledKey.IsStale(_settings, refused, running));

        PlayitInstalledKey.Forget(_settings, _service);
        Assert.False(PlayitInstalledKey.IsStale(_settings, refused, running));   // nothing left to forget
    }

    [Fact]
    public void TheServicesFileWinsOverTheCopyAndTheCopyOverAnOldFile()
    {
        string Write(string name, string key)
        {
            var path = Path.Combine(_folder.FullName, name);
            File.WriteAllText(path, $"last_update = 1\nsecret_key = \"{key}\"\n");
            return path;
        }
        var service = Write("service.toml", "service");
        var old = Write("old.toml", "old");

        Assert.Equal("service", PlayitKeys.InstalledFrom(service, "copy", [old]));
        Assert.Equal("copy", PlayitKeys.InstalledFrom("missing", "copy", [old]));
        Assert.Equal("old", PlayitKeys.InstalledFrom("missing", null, [old]));
    }

    // --- reading it: the real command, without the permission ---

    private static int Cmd(string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), arguments)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })!;
        p.WaitForExit();
        return p.ExitCode;
    }

    [Fact]
    public async Task TheCommandHandsTheFileOverWithoutLeavingACopy()
    {
        if (!OperatingSystem.IsWindows()) return;
        var file = Path.Combine(_folder.FullName, "playit.toml");
        await File.WriteAllTextAsync(file, $"secret_key = \"{Key}\"\r\n");

        var text = await PlayitInstalledKey.ReadWindowsAsync(file, Cmd);

        Assert.Equal(Key, PlayitKeys.KeyOf(text!.Split('\n')));
        Assert.Equal([file], _folder.GetFiles().Select(f => f.FullName));
    }

    [Fact]
    public async Task AFileThatIsNotThereOrAnOddPathGivesNothing()
    {
        if (!OperatingSystem.IsWindows()) return;

        Assert.Null(await PlayitInstalledKey.ReadWindowsAsync(Path.Combine(_folder.FullName, "none"), Cmd)
            .WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Null(await PlayitInstalledKey.ReadWindowsAsync("C:\\a\" & calc & \"", _ => throw new InvalidOperationException()));
    }

    [Fact]
    public async Task DecliningThePromptIsToldApartAndDoesNotHang()
    {
        if (!OperatingSystem.IsWindows()) return;

        var declined = PlayitInstalledKey.ReadWindowsAsync("C:\\x", _ => throw new OperationCanceledException());
        await Assert.ThrowsAsync<OperationCanceledException>(() => declined.WaitAsync(TimeSpan.FromSeconds(20)));
        // It ended well and wrote nothing.
        Assert.Null(await PlayitInstalledKey.ReadWindowsAsync("C:\\x", _ => 0).WaitAsync(TimeSpan.FromSeconds(20)));
    }

    // --- the button ---

    private static AccountLane Lane(PlayitAccountStatus.Input input) => PlayitAccountStatus.Build(input).Lanes[1];

    private static PlayitAccountStatus.Input Protected(PlayitState state, InstalledAnswer answer) => new(
        HasInstalledKey: true, Found: true, ServiceInstalled: true, ServiceState: state, Installed: answer,
        InstalledProtected: true, CanShowNames: true);

    [Theory]
    [InlineData(PlayitState.Running, InstalledAnswer.Running, LaneAction.StopService)]
    [InlineData(PlayitState.Stopped, InstalledAnswer.Stopped, LaneAction.StartService)]
    public void ItIsOfferedOnAndOff(PlayitState state, InstalledAnswer answer, LaneAction service) =>
        Assert.Equal([LaneAction.ShowNames, service], Lane(Protected(state, answer)).Actions);

    [Fact]
    public void OnceReadItIsForgettingThatIsOffered()
    {
        var lane = Lane(Protected(PlayitState.Running, InstalledAnswer.Running) with
        { InstalledProtected = false, HasKeyCopy = true, InstalledReadOnly = true });

        Assert.Equal([LaneAction.ForgetKey, LaneAction.StopService], lane.Actions);
        // The app has the key now, and what is true of it is what it may do.
        Assert.EndsWith(Localizer.Get("Pa_Inst_ReadOnly"), lane.Text);
    }

    [Fact]
    public void ItIsNotOfferedWhereThereIsNothingToRead()
    {
        var running = Protected(PlayitState.Running, InstalledAnswer.Running);

        Assert.Equal([LaneAction.StopService], Lane(running with { CanShowNames = false }).Actions);
        Assert.Equal([LaneAction.StopService], Lane(running with { Installed = InstalledAnswer.NotSetUp }).Actions);
        Assert.Empty(Lane(running with { RunningByHand = true }).Actions);
    }

    // --- what it is for ---

    [Fact]
    public async Task WithTheKeyEveryTunnelHasItsNameAndItsKind()
    {
        // The service still answers, and tells the same tunnels without either.
        PlayitTunnel Told(string id, int port) => new(id, "", port, id + ".example", null,
            Proto: PlayitTunnel.UnknownProtocol, Owner: TunnelOwner.Installed)
        { FromService = true };
        PlayitTunnel Read(string id, int port, string name, string proto, string type) => new(id, name, port,
            id + ".example", null, proto, Type: type, AgentName: "My PC");

        var tunnels = await PlayitTunnelCache.WithInstalledAsync(
            () => Task.FromResult(new InstalledReading(InstalledAnswer.Running,
                [Told("a", 25565), Told("b", 19132), Told("c", 24454), Told("d", 25565)])),
            ["installed"], _ => Task.FromResult(new List<PlayitTunnel>
            {
                Read("a", 25565, "Survival", "tcp", "minecraft-java"),
                Read("b", 19132, "Survival (Bedrock)", "udp", PlayitTunnel.NetherNetType),
                Read("c", 24454, "Voice", "udp", ""),
                Read("d", 25565, "Old", "udp", "minecraft-bedrock"),
            }));

        Assert.Equal([("Survival", "tcp"), ("Survival (Bedrock)", "udp"), ("Voice", "udp"), ("Old", "udp")],
            tunnels.Select(t => (t.Name, t.Proto)));
        Assert.All(tunnels, t => Assert.Equal(("My PC", false), (t.AgentName, t.FromService)));
    }
}

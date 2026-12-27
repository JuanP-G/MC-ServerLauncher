using System.IO.Compression;
using System.Net;
using System.Net.Http;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// Moving a Bedrock server to another build and back, with archives made here: nothing reaches Mojang
/// and no server runs.
/// </summary>
public sealed class BedrockUpdateTests : IDisposable
{
    private const string Old = "1.26.9.2", New = "1.26.10.1";

    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-bds-up-").FullName;
    private readonly ServerConfig _config;
    private readonly List<string> _did = [];
    private bool _running;
    private bool _converting;
    private Queue<int?> _online = new();
    private BedrockRelease _release = Release(New);
    private int _downloads;
    private bool _backupFails;
    private Func<bool> _canStart = () => true;

    public BedrockUpdateTests()
    {
        Write(BedrockServer.ExecutableName, "old program");
        Write("server.properties", "level-name=Casa\nserver-name=mine\n");
        Write("behavior_packs/vanilla/manifest.json", "old pack");
        Write("config/default/permissions.json", "mine");
        Write("worlds/Casa/level.dat", "old world");
        _config = new ServerConfig { FolderPath = _folder, Type = ServerType.Bedrock, GameVersion = Old };
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private static BedrockRelease Release(string version, bool preview = false) => new(version,
        $"https://www.minecraft.net/bedrockdedicatedserver/bin-win/bedrock-server-{version}.zip", preview);

    private void Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Text(string name) => File.ReadAllText(Path.Combine(_folder, name));
    private bool Has(string name) => Path.Exists(Path.Combine(_folder, name));

    private sealed class Releases(Func<BedrockRelease> latest) : BedrockReleases
    {
        public override Task<BedrockRelease> GetLatestAsync(bool preview, CancellationToken ct = default) =>
            Task.FromResult(latest());
    }

    private sealed class Serves(Func<byte[]> archive) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(archive()),
                RequestMessage = request,
            });
    }

    private byte[] Archive()
    {
        _downloads++;
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create))
            foreach (var (name, text) in new[]
                     {
                         (BedrockServer.ExecutableName, "new program"), ("server.properties", "theirs"),
                         ("behavior_packs/vanilla/manifest.json", "new pack"), ("added/file.txt", "added"),
                         ("config/default/permissions.json", "theirs"), ("config/new.json", "theirs"),
                     })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        return memory.ToArray();
    }

    private BedrockUpdateViewModel Update(BedrockInstall? install = null)
    {
        var backups = new WorldBackupService();
        return new BedrockUpdateViewModel(_config, new BedrockUpdateHost(
                IsRunning: () => _running,
                CanStart: () => !_running && !_converting && _canStart(),
                AskOnline: () => Task.FromResult(_online.Count > 0 ? _online.Dequeue() : 0),
                SetConverting: on => _converting = on,
                TellPlayers: _ => _did.Add("tell"),
                StopAsync: () => { _did.Add("stop"); _running = false; return Task.CompletedTask; },
                StartAsync: () => { _did.Add("start"); _running = true; return Task.CompletedTask; },
                BackUpAsync: () =>
                {
                    _did.Add("backup");
                    return _backupFails ? Task.FromResult<string?>(null) : backups.CreateBackupAsync(_config, "before-update");
                },
                RestoreAsync: zip => { _did.Add("restore"); return backups.RestoreBackupAsync(_config, zip); },
                Say: _ => { },
                Save: () => _did.Add("save")),
            new Releases(() => _release),
            install ?? new BedrockInstall(new HttpClient(new Serves(Archive)), _ => true))
        { Warning = TimeSpan.Zero, Settling = TimeSpan.FromMilliseconds(200) };
    }

    [Theory]
    [InlineData("1.26.10.1", "1.26.9.2", true)]
    [InlineData("1.26.9.2", "1.26.10.1", false)]
    [InlineData("1.26.9.2", "1.26.9.2", false)]
    [InlineData("1.26.9.2", "", true)]
    [InlineData("rubbish", "1.26.9.2", false)]
    public void VersionsAreComparedAsNumbers(string offered, string installed, bool newer) =>
        Assert.Equal(newer, BedrockReleases.IsNewer(offered, installed));

    [Fact]
    public async Task AnUpdateKeepsWhatIsTheOwnersAndCanBeTakenBackWithItsWorld()
    {
        _running = true;
        _online = new([2]);
        var update = Update();
        await update.CheckAsync(preview: false);
        Assert.True(update.HasUpdate);

        _config.BedrockProtocol = 2259;
        await update.UpdateCommand.ExecuteAsync(null);

        Assert.Null(update.Problem);
        Assert.Equal(0, _config.BedrockProtocol);   // the new build speaks another
        Assert.Equal(["tell", "stop", "backup", "save", "start"], _did);
        Assert.Equal("new program", Text(BedrockServer.ExecutableName));
        Assert.Equal("new pack", Text("behavior_packs/vanilla/manifest.json"));
        Assert.Equal("mine", Text("config/default/permissions.json"));
        Assert.Contains("mine", Text("server.properties"));
        Assert.Equal(New, _config.GameVersion);
        Assert.False(update.HasUpdate);
        Assert.False(Has(".bedrock-install"));

        Write("worlds/Casa/level.dat", "world the new build saved");
        _config.BedrockUpdates = BedrockUpdatePolicy.Automatic;
        _did.Clear();
        await update.GoBackAsync();

        Assert.Null(update.Problem);
        Assert.Equal(["stop", "restore", "save", "start"], _did);
        Assert.Equal("old program", Text(BedrockServer.ExecutableName));
        Assert.Equal("old pack", Text("behavior_packs/vanilla/manifest.json"));
        Assert.Equal("old world", Text("worlds/Casa/level.dat"));
        Assert.False(Has("added/file.txt"));
        Assert.Equal(Old, _config.GameVersion);
        Assert.Equal(BedrockUpdatePolicy.Notify, _config.BedrockUpdates);   // or it would update again by itself
        Assert.Null(update.Previous);

        // What was built since is not lost, as the question before going back says.
        var kept = Assert.Single(new WorldBackupService().ListBackups(_config), b => b.Trigger == "before-restore");
        using var zip = ZipFile.OpenRead(kept.FilePath);
        using var level = new StreamReader(zip.Entries.Single(e => e.Name == "level.dat").Open());
        Assert.Equal("world the new build saved", level.ReadToEnd());
    }

    [Fact]
    public async Task AFileSomethingElseHoldsForAMomentDoesNotUndoTheUpdate()
    {
        var update = Update();
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);

        // As an antivirus does with what has just been written: the kept build cannot be cleared yet.
        var held = new FileStream(Path.Combine(_folder, ".bedrock-previous", "files", BedrockServer.ExecutableName),
            FileMode.Open, FileAccess.Read, FileShare.Read);
        var letGo = Task.Run(async () => { await Task.Delay(400); held.Dispose(); });
        _release = Release("1.26.11.0");
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);
        await letGo;

        Assert.Null(update.Problem);
        Assert.Equal("1.26.11.0", _config.GameVersion);
        Assert.Equal(New, update.Previous!.Version);
        Assert.False(Has(".bedrock-undo"));
    }

    [Fact]
    public void WhatIsNotThereIsNotWaitedFor()
    {
        var tries = 0;
        Assert.Throws<FileNotFoundException>(() => Patiently.Do(() => { tries++; throw new FileNotFoundException(); }));
        Assert.Equal(1, tries);
        Patiently.Do(() => { if (++tries < 4) throw new IOException("held"); });
        Assert.Equal(4, tries);
    }

    [Fact]
    public async Task WithoutACopyOfTheWorldNothingIsChanged()
    {
        _running = _backupFails = true;
        var update = Update();
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);

        Assert.NotNull(update.Problem);
        Assert.Equal("old program", Text(BedrockServer.ExecutableName));
        Assert.Equal(Old, _config.GameVersion);
        Assert.True(_running);
    }

    [Fact]
    public async Task AWorldOnlyTheNewBuildHasOpenedIsNotGivenToTheOldOne()
    {
        Directory.Delete(Path.Combine(_folder, "worlds"), recursive: true);
        var update = Update();
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);
        Assert.Null(update.Problem);
        Assert.Null(update.Previous!.Backup);

        Write("worlds/Casa/level.dat", "made by the new build");
        await update.GoBackAsync();
        Assert.NotNull(update.Problem);
        Assert.Equal("new program", Text(BedrockServer.ExecutableName));

        Directory.Delete(Path.Combine(_folder, "worlds"), recursive: true);
        await update.GoBackAsync();
        Assert.Null(update.Problem);
        Assert.Equal("old program", Text(BedrockServer.ExecutableName));
    }

    [Fact]
    public async Task AServerThatWasRunningIsStartedAgainWhateverHappens()
    {
        _running = true;
        _canStart = () => false;
        var update = Update();
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);

        Assert.NotNull(update.Problem);
        Assert.Equal(["stop", "start"], _did);
        Assert.Equal("old program", Text(BedrockServer.ExecutableName));
    }

    [Fact]
    public async Task ItWaitsForTheServerToBeKnownAsStopped()
    {
        _running = true;
        var asked = 0;
        _canStart = () => ++asked > 2;
        var update = Update();
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);

        Assert.Null(update.Problem);
        Assert.Equal(New, _config.GameVersion);
    }

    [Fact]
    public async Task WhatFailedByItselfIsNotTriedAgainUntilThereIsAnother()
    {
        _config.BedrockUpdates = BedrockUpdatePolicy.Automatic;
        _running = _backupFails = true;
        var update = Update();
        var now = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        await update.TickAsync(now);
        Assert.Equal(["stop", "backup", "start"], _did);
        Assert.True(update.ShowNotice);

        _did.Clear();
        await update.TickAsync(now.AddMinutes(10));
        Assert.Empty(_did);
        Assert.Equal(1, _downloads);

        _backupFails = false;
        _release = Release("1.26.11.0");
        await update.TickAsync(now.AddDays(1));
        Assert.Equal("1.26.11.0", _config.GameVersion);
    }

    [Fact]
    public async Task ARepairDownloadsBeforeItStopsTheServerAndLeavesTheOwnersFiles()
    {
        _config.GameVersion = New;
        _running = true;
        var broken = Update(new BedrockInstall(new HttpClient(new Serves(() => "not a zip"u8.ToArray())), _ => true));
        await broken.CheckAsync(preview: false);
        await broken.RepairAsync();
        Assert.NotNull(broken.Problem);
        Assert.Empty(_did);

        var update = Update();
        await update.CheckAsync(preview: false);
        await update.RepairAsync();
        Assert.Null(update.Problem);
        Assert.Equal(["stop", "start"], _did);
        Assert.Equal("new program", Text(BedrockServer.ExecutableName));
        Assert.Contains("mine", Text("server.properties"));
        Assert.Equal("old world", Text("worlds/Casa/level.dat"));
        Assert.Null(update.Previous);
        Assert.False(Has(".bedrock-install"));
    }

    [Fact]
    public void HowToKeepUpIsSavedAtOnce()
    {
        Update().PolicyChanged();
        Assert.Equal(["save"], _did);
    }

    [Fact]
    public async Task ADownloadThatFailsNeverStopsTheServer()
    {
        _running = true;
        var update = Update(new BedrockInstall(new HttpClient(new Serves(() => "not a zip"u8.ToArray())), _ => true));
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);

        Assert.NotNull(update.Problem);
        Assert.Empty(_did);
        Assert.True(_running);
        Assert.Equal("old program", Text(BedrockServer.ExecutableName));
    }

    [Fact]
    public async Task AFileThatCannotBeReplacedLeavesTheOldBuildWhole()
    {
        _running = true;
        var update = Update();
        await update.CheckAsync(preview: false);
        // A folder where the new build has a file: whatever the cause, the move fails halfway.
        Directory.CreateDirectory(Path.Combine(_folder, "added", "file.txt", "in the way"));

        await update.UpdateCommand.ExecuteAsync(null);

        Assert.NotNull(update.Problem);
        Assert.Equal("old program", Text(BedrockServer.ExecutableName));
        Assert.Equal("old pack", Text("behavior_packs/vanilla/manifest.json"));
        Assert.Equal(Old, _config.GameVersion);
        Assert.False(Has(".bedrock-undo"));
        Assert.True(_running);   // it was running, so it is again

        // What was moved and undone is not in the prepared build any more: the next try downloads it.
        Directory.Delete(Path.Combine(_folder, "added"), recursive: true);
        await update.UpdateCommand.ExecuteAsync(null);
        Assert.Null(update.Problem);
        Assert.Equal(2, _downloads);
        Assert.Equal("new pack", Text("behavior_packs/vanilla/manifest.json"));
    }

    [Fact]
    public async Task ByItselfItOnlyUpdatesWithNobodyOn()
    {
        _config.BedrockUpdates = BedrockUpdatePolicy.Automatic;
        _running = true;
        var update = Update();
        var now = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);

        _online = new([1]);
        await update.TickAsync(now);
        _online = new([null]);          // it does not answer: not the same as nobody
        await update.TickAsync(now);
        Assert.Equal(0, _downloads);

        _online = new([0, 1]);          // somebody came in while it downloaded
        await update.TickAsync(now);
        Assert.Equal(1, _downloads);
        Assert.Empty(_did);

        _online = new([0, 0, 0]);
        await update.TickAsync(now);
        Assert.Equal(1, _downloads);    // what was downloaded is used
        Assert.Equal(["stop", "backup", "save", "start"], _did);
        Assert.Equal(New, _config.GameVersion);
    }

    [Fact]
    public async Task WithUpdatesOffNothingIsLookedForAndNothingIsSaid()
    {
        _config.BedrockUpdates = BedrockUpdatePolicy.Never;
        var update = Update();
        await update.TickAsync(DateTime.UtcNow);
        Assert.Null(update.Latest);

        await update.CheckAsync(preview: false);
        Assert.True(update.HasUpdate);
        Assert.False(update.ShowNotice);
    }

    [Fact]
    public async Task AnOlderBuildOfTheOtherChannelIsNotOffered()
    {
        _config.BedrockPreview = true;
        _config.GameVersion = "1.26.80.20";
        _release = Release(New);
        var update = Update();
        await update.CheckAsync(preview: false);
        Assert.False(update.HasUpdate);

        _release = Release("1.26.80.21");
        await update.CheckAsync(preview: false);
        Assert.True(update.HasUpdate);
        Assert.False(update.ShowNotice);   // the notice is about the channel the server is on
    }

    [Fact]
    public async Task ItDoesNotGoBackWithoutTheWorldFromBefore()
    {
        var update = Update();
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);
        foreach (var zip in Directory.GetFiles(Path.Combine(_folder, "backups"), "*.zip")) File.Delete(zip);

        await update.GoBackAsync();

        Assert.NotNull(update.Problem);
        Assert.Equal("new program", Text(BedrockServer.ExecutableName));
    }

    [Fact]
    public async Task TheCopyThatGoesWithThePreviousBuildIsNeverPruned()
    {
        _config.ManualBackupRetention = 1;
        var update = Update();
        await update.CheckAsync(preview: false);
        await update.UpdateCommand.ExecuteAsync(null);
        var paired = update.Previous!.Backup!;

        var now = DateTime.Now.AddMinutes(1);
        var backups = new WorldBackupService { Now = () => now = now.AddSeconds(1) };
        for (var i = 0; i < 3; i++) await backups.CreateBackupAsync(_config, "manual");

        Assert.True(Has("backups/" + paired));
    }

    [Fact]
    public void AnUpdateCutShortIsUndoneOnTheNextStart()
    {
        // As it is left when the computer goes off halfway: some files moved, the record written.
        Write(".bedrock-undo/build.json",
            """{"Version":"1","Preview":false,"Backup":null,"Added":["added/file.txt","../outside.txt"]}""");
        Write(".bedrock-undo/files/" + BedrockServer.ExecutableName, "old program");
        Write(BedrockServer.ExecutableName, "new program");
        Write("added/file.txt", "added");
        var outside = Path.Combine(Path.GetDirectoryName(_folder)!, "outside.txt");
        File.WriteAllText(outside, "not the server's");
        try
        {
            BedrockPrevious.Recover(_folder);
            Assert.Equal("old program", Text(BedrockServer.ExecutableName));
            Assert.False(Has("added/file.txt"));
            Assert.False(Has(".bedrock-undo"));
            Assert.True(File.Exists(outside));
        }
        finally
        {
            File.Delete(outside);
        }
    }
}

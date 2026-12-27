using System.IO.Compression;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Copying the world of a Bedrock server that is running.</summary>
public sealed class BedrockLiveBackupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-bds-copy-").FullName;
    private readonly FakeBackupHost _server;
    private readonly BackupCoordinator _coordinator;

    public BedrockLiveBackupTests()
    {
        File.WriteAllText(Path.Combine(_folder, BedrockServer.ExecutableName), "program");
        File.WriteAllText(Path.Combine(_folder, "server.properties"), "level-name=My world\n");
        var db = Directory.CreateDirectory(Path.Combine(_folder, "worlds", "My world", "db")).FullName;
        File.WriteAllText(Path.Combine(db, "000003.log"), "HELDnewer");
        File.WriteAllText(Path.Combine(db, "000009.log"), "made after the list");
        File.WriteAllText(Path.Combine(_folder, "worlds", "My world", "level.dat"), "level");

        _server = new FakeBackupHost(_folder) { IsProcessRunning = true, CanTellWhoPlayed = false };
        _server.Config.Type = ServerType.Bedrock;
        _coordinator = new BackupCoordinator(_server, new WorldBackupService());
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private async Task UntilSent(string command)
    {
        for (var i = 0; i < 500; i++)
        {
            if (_server.Commands.Contains(command)) return;
            await Task.Delay(10);
        }
        throw new TimeoutException($"'{command}' was never sent");
    }

    [Fact]
    public async Task TheCopyHoldsExactlyWhatTheServerListedCutWhereItSaid()
    {
        var copy = _coordinator.BackupAsync("manual");
        await UntilSent("save query");
        _coordinator.FilesReady([new("My world/db/000003.log", 4), new("My world/level.dat", 5)]);

        Assert.Equal(BackupResult.Made, await copy.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal("save hold", _server.Commands[0]);
        Assert.Equal("save resume", _server.Commands[^1]);

        var zip = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "backups"), "*.zip"));
        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(2, archive.Entries.Count(e => e.Name.Length > 0 && !e.Name.EndsWith(".json")));
        using var log = new StreamReader(archive.Entries.Single(e => e.Name == "000003.log").Open());
        Assert.Equal("HELD", await log.ReadToEndAsync());
    }

    [Fact]
    public async Task ACancelledCopyStillLetsTheServerWriteAgain()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BedrockLiveBackup.RunAsync(
            new WorldBackupService(), _server.Config, "manual", _server.SendToConsole,
            _ => Task.FromResult<IReadOnlyList<BedrockSavedFile>?>([new("My world/level.dat", 5)]),
            log: null, cancel.Token));

        Assert.Equal("save resume", _server.Commands[^1]);
    }

    [Fact]
    public async Task WithoutTheListThereIsNoCopy()
    {
        await Assert.ThrowsAsync<UserFacingException>(() => BedrockLiveBackup.RunAsync(
            new WorldBackupService(), _server.Config, "manual", _server.SendToConsole,
            _ => Task.FromResult<IReadOnlyList<BedrockSavedFile>?>(null), log: null, CancellationToken.None));

        Assert.Equal(BedrockLiveBackup.MaxQuestions, _server.Commands.Count(c => c == "save query"));
        Assert.Equal("save resume", _server.Commands[^1]);
        Assert.False(Directory.Exists(Path.Combine(_folder, "backups"))
                     && Directory.EnumerateFiles(Path.Combine(_folder, "backups"), "*.zip").Any());
    }
}

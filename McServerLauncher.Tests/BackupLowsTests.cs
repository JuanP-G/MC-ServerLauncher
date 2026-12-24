using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>A locked backup says why it was not deleted, and two copies in one second both exist.</summary>
[Collection("avalonia")]
public class BackupLowsTests(AvaloniaFixture ui) : IDisposable
{
    private sealed class AcceptingDialogs : IDialogService
    {
        public Task<PlayitAnswer?> AskPlayitAccountAsync() => Task.FromResult<PlayitAnswer?>(null);

        public Task<string?> PickZipDestinationAsync(string title, string suggestedName) =>
            Task.FromResult<string?>(null);

        public Task<MissingDependenciesChoice> AskMissingDependenciesAsync(string serverName,
            IReadOnlyList<ContentDependencyCheck.Missing> missing) =>
            Task.FromResult(MissingDependenciesChoice.Cancel);

        public Task ShowAsync(string message, string title) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message, string title) =>
            Task.FromResult(true);
    }

    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-backuplows-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private ServerConfig Config() => new() { Name = "copias", FolderPath = _folder };

    [Fact]
    public void ALockedBackupSaysWhyItIsStillThere()
    {
        if (!OperatingSystem.IsWindows()) return;   // elsewhere an open file can be deleted

        ui.Run(() =>
        {
            var dir = Directory.CreateDirectory(Path.Combine(_folder, "backups")).FullName;
            var zip = Path.Combine(dir, "world-20261130-120000--manual.zip");
            File.WriteAllBytes(zip, new byte[16]);

            var server = new ServerViewModel(Config());
            server.Backups.EnsureLoaded();

            var dialogs = Shell.Dialogs;
            Shell.Dialogs = new AcceptingDialogs();
            try
            {
                using (File.Open(zip, FileMode.Open, FileAccess.Read, FileShare.None))
                    server.Backups.DeleteCommand.Execute(server.Backups.Items.Single());
            }
            finally { Shell.Dialogs = dialogs; }

            Assert.True(File.Exists(zip));
            Assert.Contains(Localizer.Get("Err_FileInUse").Split('{')[0], server.Backups.StatusText);
        });
    }

    [Fact]
    public async Task TwoCopiesInTheSameSecondBothExist()
    {
        var world = Directory.CreateDirectory(Path.Combine(_folder, "world")).FullName;
        File.WriteAllText(Path.Combine(world, "level.dat"), "x");
        var service = new WorldBackupService { Now = () => new DateTime(2026, 11, 30, 12, 0, 0) };
        var config = Config();

        var first = await service.CreateBackupAsync(config, "manual");
        var second = await service.CreateBackupAsync(config, "manual");

        Assert.NotEqual(first, second);
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(second));
        Assert.All(service.ListBackups(config), b => Assert.Equal("manual", b.Trigger));
        Assert.Equal(2, service.ListBackups(config).Count);
    }
}

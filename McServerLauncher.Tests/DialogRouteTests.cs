using System.IO.Compression;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>What a view model does with each answer, with no window: the dialogs are a stand-in.</summary>
[Collection("avalonia")]   // it swaps Shell.Dialogs, as BackupLowsTests does
public sealed class DialogRouteTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-dialogs").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort */ }
    }

    private sealed class Answering : IDialogService
    {
        public Task<PlayitAnswer?> AskPlayitAccountAsync() => Task.FromResult<PlayitAnswer?>(null);

        public bool Yes { get; init; }
        public MissingDependenciesChoice Missing { get; init; }
        public List<string> Asked { get; } = [];

        public Task ShowAsync(string message, string title) => Task.CompletedTask;

        public Task<bool> ConfirmAsync(string message, string title)
        {
            Asked.Add(message);
            return Task.FromResult(Yes);
        }

        public Task<string?> PickZipDestinationAsync(string title, string suggestedName) =>
            Task.FromResult<string?>(null);

        public Task<MissingDependenciesChoice> AskMissingDependenciesAsync(string serverName,
            IReadOnlyList<ContentDependencyCheck.Missing> missing)
        {
            Asked.Add(serverName);
            return Task.FromResult(Missing);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheModsTabAsksThroughTheDialogsItWasGiven(bool answer)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "mods")).FullName, "a.jar");
        File.WriteAllText(file, "jar");
        var dialogs = new Answering { Yes = answer };
        var mods = new ServerModsViewModel(
            new ServerConfig { Name = "t", FolderPath = _folder, Type = ServerType.Fabric },
            new ModrinthService(), dialogs);

        await mods.DeleteModCommand.ExecuteAsync(new ModItem(file, "a.jar", isEnabled: true));

        Assert.Single(dialogs.Asked);
        Assert.Equal(!answer, File.Exists(file));
    }

    [Theory]
    [InlineData(MissingDependenciesChoice.Cancel, false)]
    [InlineData(MissingDependenciesChoice.StartAnyway, true)]
    public async Task TheStartWaitsOnWhatIsSaidAboutAMissingMod(MissingDependenciesChoice choice, bool starts)
    {
        var mods = Directory.CreateDirectory(Path.Combine(_folder, "mods")).FullName;
        using (var zip = ZipFile.Open(Path.Combine(mods, "needs.jar"), ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open());
            writer.Write("""{"schemaVersion":1,"id":"needs","version":"1","depends":{"notthere":"*"}}""");
        }
        var preflight = new StartPreflight(
            new ServerConfig { Name = "Mundo", FolderPath = _folder, Type = ServerType.Fabric },
            new PreflightHost(() => "Mundo", _ => { }, () => { }, (_, _) => Task.CompletedTask),
            new JavaService(), new PortService(), new ServerPropertiesService());
        var dialogs = new Answering { Missing = choice };

        var before = Shell.Dialogs;
        Shell.Dialogs = dialogs;
        try
        {
            Assert.Equal(starts, await preflight.CheckContentDependenciesAsync(isAutoRestart: false));
        }
        finally { Shell.Dialogs = before; }

        Assert.Equal(["Mundo"], dialogs.Asked);
    }
}

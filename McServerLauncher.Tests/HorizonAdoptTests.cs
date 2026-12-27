using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Taking over a folder that already holds a Horizon server.</summary>
public sealed class HorizonAdoptTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("hz-adopt").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Toml(string extra = "") => File.WriteAllText(HorizonConfig.PathIn(_folder),
        "[server]\nport = 25612\n[world]\nname = \"mundo\"\n[engine]\nresources = \"C:/elsewhere\"\n" + extra);

    private ExistingServerForm Form() => new(
        Name: "Mine", Folder: _folder, Type: ServerType.Horizon, GameVersion: null, JarFile: null,
        MinRamGb: 2, MaxRamGb: 4, JavaPath: "java", Playit: false, Crossplay: true,
        MultiVersion: true, Hydraulic: false);

    [Fact]
    public void ItsServerTomlSaysWhatTheFolderIsWhateverJarsAreInIt()
    {
        Toml();
        File.WriteAllText(Path.Combine(_folder, "server.jar"), "not looked at");
        Directory.CreateDirectory(Path.Combine(_folder, "mundo"));
        File.WriteAllText(Path.Combine(_folder, "mundo", "level.dat"), "x");

        var found = new ServerDetectionService().Detect(_folder);

        Assert.Equal(ServerType.Horizon, found.Type);
        Assert.Equal("26.3", found.GameVersion);
        Assert.Equal(25612, found.Port);
        Assert.True(found.HasWorld);
        Assert.True(found.IsComplete);
        // No jar to launch in the folder, and nothing to ask about one.
        Assert.Null(ExistingServer.Problem(Form(), found, []));
    }

    [Theory]
    [InlineData(25612, false)]
    [InlineData(25700, true)]
    public async Task ItIsPointedAtTheAppsBuildAndTakenWithoutJava(int port, bool portWritten)
    {
        Toml();
        var writes = new List<(string Folder, IDictionary<string, string> Changes, string Program)>();
        var service = new ServerProvisioningService(
            horizonBuild: _ => Task.FromResult(new HorizonSetup.Ready(
                "nightly-2026-12-06-11cd443", "the-program", "C:\\data\\resources", "26.3")),
            horizonWrite: (folder, changes, program) => writes.Add((folder, changes, program)));
        var found = new ServerDetectionService().Detect(_folder);

        var config = await service.AdoptAsync(Form(), found, port, version: null, writeEula: false, _ => { });

        var write = Assert.Single(writes);
        Assert.Equal((_folder, "the-program"), (write.Folder, write.Program));
        Assert.Equal("C:/data/resources", write.Changes["toml:engine.resources"]);
        Assert.Equal(portWritten, write.Changes.ContainsKey("server-port"));
        Assert.Equal(ServerType.Horizon, config.Type);
        Assert.Equal("nightly-2026-12-06-11cd443", config.ModLoaderVersion);
        Assert.Equal(HorizonInstall.ServerExecutableName, config.JarFile);
        Assert.Empty(config.JavaPath);
        Assert.False(config.CrossplayEnabled);
        Assert.False(config.MultiVersionEnabled);
    }

    /// <remarks>
    /// The folder is taken over from the new-server panel, and Horizon's own program does the writing: run
    /// on the caller's thread, one that was slow to answer froze the window.
    /// </remarks>
    [Fact]
    public async Task AHorizonSlowToWriteDoesNotHoldWhoeverAsked()
    {
        Toml();
        using var answer = new ManualResetEventSlim();
        var service = new ServerProvisioningService(
            horizonBuild: _ => Task.FromResult(new HorizonSetup.Ready("nightly-2026-12-06-11cd443", "the-program", "C:\\r", "26.3")),
            horizonWrite: (_, _, _) => answer.Wait(TimeSpan.FromSeconds(5)));

        var adopting = service.AdoptAsync(Form(), new ServerDetectionService().Detect(_folder), 25612, version: null,
            writeEula: false, _ => { });
        var returnedFirst = !adopting.IsCompleted;
        answer.Set();
        await adopting;

        Assert.True(returnedFirst);
    }
}

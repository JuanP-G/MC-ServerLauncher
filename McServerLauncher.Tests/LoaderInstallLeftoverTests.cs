using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>What a Forge or NeoForge install leaves in the server's folder, and in the user's run.bat.</summary>
public class LoaderInstallLeftoverTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-loader-").FullName;

    [Fact]
    public async Task AFailedInstallerIsNotLeftBehindWithItsLogs()
    {
        var installer = Path.Combine(_folder, "forge-installer.jar");
        foreach (var file in new[] { installer, installer + ".log", Path.Combine(_folder, "installer.log") })
            File.WriteAllText(file, "x");

        await Assert.ThrowsAnyAsync<Exception>(() => ModLoaderService.RunInstallerAndCleanAsync(
            installer, _folder, Path.Combine(_folder, "no-java-here"), null, CancellationToken.None));

        Assert.Empty(Directory.EnumerateFiles(_folder));
    }

    [Fact]
    public async Task TheUsersRunBatComesBackByteForByte()
    {
        // "Ñ" in the console's code page: not valid UTF-8 on its own.
        var mine = new byte[] { (byte)'r', (byte)'e', (byte)'m', (byte)' ', 0xA5, (byte)'\r', (byte)'\n' };
        var runBat = Path.Combine(_folder, "run.bat");
        File.WriteAllBytes(runBat, mine);
        var service = new LoaderChangeService(new OfflineVersions(), new OverwritingInstaller(), java: new NoJava());

        await service.ConvertAsync(new LoaderChange(_folder, ServerType.Vanilla, ServerType.Forge,
            new MinecraftVersion { Id = "1.21.1" }, "java", 1, 2, KeepRunBat: true), _ => { });

        Assert.Equal(mine, File.ReadAllBytes(runBat));
    }

    private sealed class OfflineVersions : MinecraftVersionService
    {
        public override Task<VersionDetails> GetVersionDetailsAsync(MinecraftVersion version,
            CancellationToken ct = default) => Task.FromResult(new VersionDetails("", 21, null));
    }

    private sealed class NoJava : JavaService
    {
        public override Task<string> EnsureJavaAsync(int requiredMajor, IProgress<string>? log,
            CancellationToken ct = default) => Task.FromResult("java");
    }

    private sealed class OverwritingInstaller : ServerJarInstaller
    {
        public override Task<InstallResult> InstallAsync(ServerType type, string folder, string mcVersion,
            MinecraftVersionService.VersionDetails? details, string javaPath, int minRamGb, int maxRamGb,
            IProgress<string>? log, bool writeLoaderJvmArgs = true, string? loaderVersion = null,
            CancellationToken ct = default)
        {
            File.WriteAllText(Path.Combine(folder, "run.bat"), "the loader's own");
            return Task.FromResult(new InstallResult("", "52.0.0", "1.21.1-52.0.0"));
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* best-effort */ }
    }
}

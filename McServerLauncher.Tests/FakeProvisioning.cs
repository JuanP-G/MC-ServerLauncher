using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>The service that makes servers, with nothing downloaded: no list of versions, no Java and an empty jar.</summary>
internal static class FakeProvisioning
{
    /// <param name="jarFormat">The world format the made-up jar says it writes.</param>
    /// <param name="whileInstalling">Runs in place of the download, for what can happen meanwhile.</param>
    /// <param name="worlds">What copies the worlds; the real one when null.</param>
    public static ServerProvisioningService Service(int jarFormat, Action? whileInstalling = null, WorldImporter? worlds = null) =>
        new(new OfflineVersions(), new FakeInstaller(jarFormat, whileInstalling), java: new NoJava(), worlds: worlds);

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

    private sealed class FakeInstaller : ServerJarInstaller
    {
        private readonly int _format;
        private readonly Action? _before;

        public FakeInstaller(int format, Action? before)
        {
            _format = format;
            _before = before;
        }

        public override Task<InstallResult> InstallAsync(ServerType type, string folder, string mcVersion,
            MinecraftVersionService.VersionDetails? details, string javaPath, int minRamGb, int maxRamGb,
            IProgress<string>? log, bool writeLoaderJvmArgs = true, string? loaderVersion = null,
            CancellationToken ct = default)
        {
            _before?.Invoke();
            TestJars.Write(Path.Combine(folder, "server.jar"), _format);
            return Task.FromResult(new InstallResult("server.jar", "", ""));
        }
    }
}

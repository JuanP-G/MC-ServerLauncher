using System.IO;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Puts the right server files on disk for a server type, whichever way that type is obtained.
/// </summary>
/// <remarks>
/// <para>
/// The ways differ more than they look: Vanilla, Paper and Purpur are a jar to download, Fabric is
/// a jar the loader builds for a version pair, Forge and NeoForge run an installer that leaves
/// no runnable jar at all and must be launched through an args file instead, and Pumpkin is not a
/// jar but an executable, which brings its Minecraft version with it.
/// </para>
/// <para>
/// This chain used to exist twice, spelled out inline in the create-server dialog and again in the
/// change-loader dialog. Every type added had to be added to both, and a type present in one and
/// missing from the other fell through to "download the vanilla jar" without complaining — you
/// would pick Purpur and quietly get Vanilla.
/// </para>
/// </remarks>
public class ServerJarInstaller
{
    private readonly MinecraftVersionService _versions;
    private readonly ModLoaderService _mods;
    private readonly PaperService _paper;
    private readonly PurpurService _purpur;
    private readonly PumpkinService _pumpkin;
    private readonly ServerCreationService _creation;
    private readonly BedrockReleases _bedrockReleases;
    private readonly BedrockInstall _bedrock;

    public ServerJarInstaller(
        MinecraftVersionService? versions = null, ModLoaderService? mods = null, PaperService? paper = null,
        PurpurService? purpur = null, ServerCreationService? creation = null, PumpkinService? pumpkin = null,
        BedrockReleases? bedrockReleases = null, BedrockInstall? bedrock = null)
    {
        _bedrockReleases = bedrockReleases ?? new BedrockReleases();
        _bedrock = bedrock ?? new BedrockInstall();
        _pumpkin = pumpkin ?? new PumpkinService();
        _versions = versions ?? new MinecraftVersionService();
        _mods = mods ?? new ModLoaderService();
        _paper = paper ?? new PaperService();
        _purpur = purpur ?? new PurpurService();
        _creation = creation ?? new ServerCreationService();
    }

    /// <summary>What the install left behind, in the shape the caller needs for its config.</summary>
    /// <remarks>
    /// An empty <c>JarFile</c> is not a failure: modern Forge and NeoForge genuinely have no
    /// runnable jar and launch through <c>ForgeArgs</c> instead. Callers must not write a run script
    /// in that case, because the loader ships its own.
    /// </remarks>
    /// <param name="JarFile">The file to launch: a jar, or the executable of a native server.</param>
    /// <param name="LoaderVersion">The loader's (or the server project's) own version.</param>
    /// <param name="ForgeArgs">The args-file id when there is no jar; empty otherwise.</param>
    /// <param name="GameVersion">
    /// The Minecraft version, when it is the install that decides it rather than the caller: a
    /// Pumpkin release serves one version of the game and nobody picks it. Null everywhere else.
    /// </param>
    public record InstallResult(string JarFile, string LoaderVersion, string ForgeArgs,
        string? GameVersion = null)
    {
        /// <summary>True when this loader launches through an args file rather than a jar.</summary>
        public bool LaunchesViaArgsFile => string.IsNullOrEmpty(JarFile);
    }

    /// <summary>Every type this can install. A type absent from here cannot be offered.</summary>
    /// <remarks>
    /// Exposed so the picker and its test can be checked against reality rather than against a list
    /// written out a second time by hand.
    /// </remarks>
    public static readonly ServerType[] Installable =
    {
        ServerType.Vanilla, ServerType.Paper, ServerType.Purpur,
        ServerType.Fabric, ServerType.Forge, ServerType.NeoForge, ServerType.Pumpkin,
        ServerType.Horizon, ServerType.Bedrock
    };

    /// <summary>
    /// Installs <paramref name="type"/> for a Minecraft version into <paramref name="folder"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The RAM figures are here because Forge and NeoForge need them written into
    /// <c>user_jvm_args.txt</c> during the install — their own run script reads that file, and
    /// without it the server ignores the memory the user asked for.
    /// </para>
    /// <para>
    /// <paramref name="writeLoaderJvmArgs"/> exists for the one caller that must not touch it: the
    /// change-loader dialog offers to keep a run script the user wrote themselves, and overwriting
    /// the memory settings it reads would quietly undo their edit.
    /// </para>
    /// <para>
    /// <paramref name="details"/> is null for a native server, which has no Mojang jar behind it;
    /// <paramref name="mcVersion"/> and the Java arguments are ignored for it too.
    /// </para>
    /// <para>
    /// <paramref name="loaderVersion"/> pins Fabric, Forge or NeoForge to one build, which is what a
    /// modpack asks for; null takes the current one. The other types ignore it.
    /// </para>
    /// </remarks>
    public virtual Task<InstallResult> InstallAsync(
        ServerType type, string folder, string mcVersion, MinecraftVersionService.VersionDetails? details,
        string javaPath, int minRamGb, int maxRamGb, IProgress<string>? log,
        bool writeLoaderJvmArgs = true, string? loaderVersion = null, CancellationToken ct = default)
    {
        switch (type)
        {
            case ServerType.Fabric:
                return InstallFabricAsync(folder, mcVersion, loaderVersion, log, ct);
            case ServerType.Paper:
                return InstallPaperAsync(folder, mcVersion, log, ct);
            case ServerType.Purpur:
                return InstallPurpurAsync(folder, mcVersion, log, ct);
            case ServerType.Forge:
                return InstallForgeAsync(folder, mcVersion, loaderVersion, javaPath, minRamGb, maxRamGb,
                    writeLoaderJvmArgs, log, ct);
            case ServerType.NeoForge:
                return InstallNeoForgeAsync(folder, mcVersion, loaderVersion, javaPath, minRamGb, maxRamGb,
                    writeLoaderJvmArgs, log, ct);
            case ServerType.Pumpkin:
                return InstallPumpkinAsync(folder, log, ct);
            case ServerType.Horizon:
                return InstallHorizonAsync(log, ct);
            case ServerType.Bedrock:
                return InstallBedrockAsync(folder, preview: false, log, ct);
            case ServerType.Vanilla:
                return InstallVanillaAsync(folder,
                    details ?? throw new ArgumentNullException(nameof(details)), log, ct);
            default:
                // Reached only by a type added to the enum and not here. Saying so beats installing
                // the vanilla jar and letting the user find out their pick was ignored.
                throw new UserFacingException(
                    Localizer.Format("Msg_TypeNotInstallableFmt", type));
        }
    }

    /// <summary>Puts the current build of a channel of the Bedrock server into <paramref name="folder"/>.</summary>
    /// <remarks>Apart from <see cref="InstallAsync"/> because of the channel, which no other type has.</remarks>
    public virtual async Task<InstallResult> InstallBedrockAsync(string folder, bool preview,
        IProgress<string>? log, CancellationToken ct = default)
    {
        log?.Report(Localizer.Get("Msg_BedrockResolving"));
        var release = await _bedrockReleases.GetLatestAsync(preview, ct);
        await _bedrock.InstallAsync(release, folder, log, ct);
        return new InstallResult(BedrockServer.ExecutableName, string.Empty, string.Empty, release.Version);
    }

    private async Task<InstallResult> InstallFabricAsync(string folder, string mcVersion, string? pinned,
        IProgress<string>? log, CancellationToken ct)
    {
        log?.Report(Localizer.Get("Msg_FabricResolving"));
        var loaderVersion = pinned ?? await _mods.GetLatestFabricLoaderVersionAsync(ct);
        // Named apart from the vanilla jar on purpose: ServerDetectionService recognises a
        // Fabric server by finding exactly this file, so renaming it makes older servers
        // come back as Vanilla.
        const string jarName = "fabric-server.jar";
        await _mods.DownloadFabricServerAsync(mcVersion, loaderVersion, Path.Combine(folder, jarName), log, ct);
        return new InstallResult(jarName, loaderVersion, string.Empty);
    }

    private async Task<InstallResult> InstallPaperAsync(string folder, string mcVersion,
        IProgress<string>? log, CancellationToken ct)
    {
        log?.Report(Localizer.Get("Msg_PaperResolving"));
        var build = await _paper.GetLatestBuildAsync(mcVersion, ct)
            ?? throw new UserFacingException(Localizer.Format("Msg_PaperNoBuild", mcVersion));

        const string jarName = "paper-server.jar";
        await _paper.DownloadPaperServerAsync(build, Path.Combine(folder, jarName), log, ct);
        return new InstallResult(jarName, build.Build.ToString(), string.Empty);
    }

    private async Task<InstallResult> InstallPurpurAsync(string folder, string mcVersion,
        IProgress<string>? log, CancellationToken ct)
    {
        log?.Report(Localizer.Get("Msg_PurpurResolving"));
        var build = await _purpur.GetLatestBuildAsync(mcVersion, ct)
            ?? throw new UserFacingException(Localizer.Format("Msg_PurpurNoBuild", mcVersion));

        const string jarName = "purpur-server.jar";
        await _purpur.DownloadPurpurServerAsync(build, Path.Combine(folder, jarName), log, ct);
        return new InstallResult(jarName, build.Build, string.Empty);
    }

    private async Task<InstallResult> InstallForgeAsync(string folder, string mcVersion, string? pinned,
        string javaPath, int minRamGb, int maxRamGb, bool writeLoaderJvmArgs, IProgress<string>? log, CancellationToken ct)
    {
        log?.Report(Localizer.Get("Msg_ForgeResolving"));
        var forgeVersion = pinned ?? await _mods.GetRecommendedForgeVersionAsync(mcVersion, ct);
        if (string.IsNullOrEmpty(forgeVersion))
            throw new UserFacingException(Localizer.Format("Msg_ForgeNoVersion", mcVersion));

        var forge = await _mods.InstallForgeServerAsync(folder, mcVersion, forgeVersion, javaPath, log, ct);

        if (forge.ArgsId is not null)
        {
            // Its own run script reads user_jvm_args.txt, so the RAM settings go there.
            if (writeLoaderJvmArgs) _creation.WriteForgeUserJvmArgs(folder, minRamGb, maxRamGb);
            return new InstallResult(string.Empty, forgeVersion, forge.ArgsId);
        }

        if (!string.IsNullOrEmpty(forge.JarFile))
            return new InstallResult(forge.JarFile!, forgeVersion, string.Empty);   // old Forge

        throw new UserFacingException(Localizer.Get("Msg_ForgeInstallNoOutput"));
    }

    private async Task<InstallResult> InstallNeoForgeAsync(string folder, string mcVersion, string? pinned,
        string javaPath, int minRamGb, int maxRamGb, bool writeLoaderJvmArgs, IProgress<string>? log, CancellationToken ct)
    {
        log?.Report(Localizer.Get("Msg_NeoForgeResolving"));
        var choice = (pinned is null
                ? await _mods.GetNeoForgeVersionAsync(mcVersion, ct)
                : new NeoForgeVersions.Choice(pinned, pinned.Contains('-')))
            ?? throw new UserFacingException(Localizer.Format("Msg_NeoForgeNoVersion", mcVersion));

        // Said before installing, not after: for six Minecraft versions a pre-release was
        // the only NeoForge there had ever been, and that is worth knowing up front.
        if (choice.IsBeta)
            log?.Report(Localizer.Format("Msg_NeoForgeBetaWarning", choice.Version));

        var neo = await _mods.InstallNeoForgeServerAsync(folder, choice.Version, javaPath, log, ct);
        if (neo.ArgsId is null)
            throw new UserFacingException(Localizer.Get("Msg_NeoForgeInstallNoOutput"));

        if (writeLoaderJvmArgs) _creation.WriteForgeUserJvmArgs(folder, minRamGb, maxRamGb);
        return new InstallResult(string.Empty, choice.Version, neo.ArgsId);
    }

    private async Task<InstallResult> InstallPumpkinAsync(string folder, IProgress<string>? log,
        CancellationToken ct)
    {
        log?.Report(Localizer.Get("Msg_PumpkinResolving"));
        var release = await _pumpkin.GetLatestReleaseAsync(ct);
        log?.Report(Localizer.Format("Msg_PumpkinFoundFmt", release.Version, release.GameVersion));

        var name = PumpkinService.ExecutableName;
        await _pumpkin.DownloadAsync(release, Path.Combine(folder, name), log, ct);
        return new InstallResult(name, release.Version, string.Empty, release.GameVersion);
    }

    /// <summary>Nothing goes into the server's folder: the build is shared and lives elsewhere.</summary>
    private static async Task<InstallResult> InstallHorizonAsync(IProgress<string>? log, CancellationToken ct)
    {
        var build = await new HorizonSetup().EnsureReadyAsync(log, ct);
        return new InstallResult(HorizonInstall.ServerExecutableName, build.Tag, string.Empty, build.GameVersion);
    }

    private async Task<InstallResult> InstallVanillaAsync(string folder,
        MinecraftVersionService.VersionDetails details, IProgress<string>? log, CancellationToken ct)
    {
        const string jarName = "server.jar";
        await _versions.DownloadFileAsync(details.ServerUrl, Path.Combine(folder, jarName), log,
            details.Sha1, ct);
        return new InstallResult(jarName, string.Empty, string.Empty);
    }
}

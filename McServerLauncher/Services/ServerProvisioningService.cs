using System.Globalization;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>What the new-server form asks for, once it has been checked and is safe to act on.</summary>
/// <param name="Name">The name shown in the app.</param>
/// <param name="Folder">The folder the server is created in.</param>
/// <param name="Type">The kind of server.</param>
/// <param name="Version">The Minecraft version, as Mojang's list knows it.</param>
/// <param name="Memory">Whether the RAM is picked by the app or by the user.</param>
/// <param name="MinRamGb">Minimum RAM in whole gigabytes.</param>
/// <param name="MaxRamGb">Maximum RAM in whole gigabytes.</param>
/// <param name="Port">The port the server listens on.</param>
/// <param name="Seed">The world seed, or null/empty for a random one.</param>
/// <param name="MultiVersion">Whether other client versions may join.</param>
/// <param name="Hydraulic">Whether Bedrock mod content is enabled.</param>
/// <param name="Playit">Whether the server goes out through a Playit tunnel.</param>
/// <param name="Crossplay">Whether Bedrock players may join (only honoured when the type allows it).</param>
/// <param name="OtherBedrockPorts">
/// The Bedrock ports the app's other servers hold. Only a native server reads it, to choose the one
/// it binds; null is "none that I know of".
/// </param>
/// <param name="AcceptEula">
/// The user ticked the EULA box. Horizon and Bedrock read it: Horizon's own set-up is what records the
/// acceptance, and Bedrock has no file to record it in, so it is asked for before anything is downloaded.
/// </param>
/// <param name="Guests">
/// The Xbox names of the only people who may join a Bedrock server; null when anybody may. No other
/// type reads it.
/// </param>
/// <param name="BedrockPreview">Whether a Bedrock server follows Mojang's Preview builds.</param>
public sealed record NewServerPlan(
    string Name, string Folder, ServerType Type, MinecraftVersion Version,
    MemoryMode Memory, int MinRamGb, int MaxRamGb, int Port, string? Seed,
    bool MultiVersion, bool Hydraulic, bool Playit, bool Crossplay,
    IReadOnlyCollection<int>? OtherBedrockPorts = null,
    bool AcceptEula = false,
    IReadOnlyList<string>? Guests = null,
    bool BedrockPreview = false);

/// <summary>
/// Makes a server on disk, or takes over a folder that already holds one: everything the new-server
/// panel does once the form has been accepted.
/// </summary>
/// <remarks>
/// <para>
/// This used to be written into the panel's click handlers, so the only way to run the create path
/// was through a window. Here it is the same steps in the same order, with the screen replaced by a
/// <c>log</c> callback: the panel keeps what is about the form (checking it, the busy state, the
/// warnings) and this keeps what is about the files. It never shows anything itself — a failure is an
/// exception for the caller to word.
/// </para>
/// <para>
/// The steps are the ones the panel has always taken: resolve the version, make sure the Java that
/// version needs exists (the Forge installer needs it too), install the jar, then write the EULA, the
/// launch script and <c>server.properties</c>.
/// </para>
/// </remarks>
public sealed class ServerProvisioningService
{
    private readonly MinecraftVersionService _versions;
    private readonly ServerJarInstaller _installer;
    private readonly ServerCreationService _creation;
    private readonly JavaService _java;
    private readonly MrpackInstaller _packs;
    private readonly WorldImporter _worlds;
    private readonly WorldBackupService _backups;
    private readonly Func<IProgress<string>, Task<HorizonSetup.Ready>> _horizonBuild;
    private readonly Action<string, IDictionary<string, string>, string> _horizonWrite;

    public ServerProvisioningService(MinecraftVersionService? versions = null,
        ServerJarInstaller? installer = null, ServerCreationService? creation = null,
        JavaService? java = null, Func<IProgress<string>, Task<HorizonSetup.Ready>>? horizonBuild = null,
        Action<string, IDictionary<string, string>, string>? horizonWrite = null,
        MrpackInstaller? packs = null, WorldImporter? worlds = null, WorldBackupService? backups = null)
    {
        _backups = backups ?? new WorldBackupService();
        _packs = packs ?? new MrpackInstaller();
        _worlds = worlds ?? new WorldImporter();
        _horizonBuild = horizonBuild ?? (progress => new HorizonSetup().EnsureReadyAsync(progress));
        _horizonWrite = horizonWrite ?? HorizonConfig.Write;
        _versions = versions ?? new MinecraftVersionService();
        _installer = installer ?? new ServerJarInstaller();
        _creation = creation ?? new ServerCreationService();
        _java = java ?? new JavaService();
    }

    /// <summary>
    /// Creates the server described by <paramref name="plan"/> and returns its configuration, ready to
    /// register.
    /// </summary>
    /// <param name="plan">The form, already checked.</param>
    /// <param name="log">Told what is happening, line by line. Called on the caller's context.</param>
    public async Task<ServerConfig> CreateAsync(NewServerPlan plan, Action<string> log)
    {
        var progress = new Progress<string>(log);
        Directory.CreateDirectory(plan.Folder);

        if (plan.Type == ServerType.Horizon)
            return await CreateHorizonAsync(plan, progress, log);

        if (ServerTypeCatalog.IsBedrock(plan.Type))
            return await CreateBedrockAsync(plan, progress, log);

        if (ServerTypeCatalog.IsNative(plan.Type))
            return await CreateNativeAsync(plan, progress, log);

        log(Localizer.Format("Msg_Resolving", plan.Version.Id));
        var details = await _versions.GetVersionDetailsAsync(plan.Version);

        // The Java this version needs goes first: the Forge installer requires a compatible one to run.
        log(Localizer.Format("Msg_CheckingJava", plan.Version.Id, details.JavaMajor));
        var javaPath = await EnsureJavaOrSystemAsync(details.JavaMajor, progress, log,
            ex => Localizer.Format("Msg_JavaPrepareFail", details.JavaMajor, ErrorMessages.Describe(ex)));

        var installed = await _installer.InstallAsync(
            plan.Type, plan.Folder, plan.Version.Id, details, javaPath, plan.MinRamGb, plan.MaxRamGb, progress);

        WriteInitialFiles(plan, installed.JarFile, javaPath, log);
        log(Localizer.Get("Msg_ServerCreated"));
        return ToConfig(plan, installed, javaPath);
    }

    /// <summary>What making a server from a modpack leaves behind.</summary>
    /// <param name="Config">The server, ready to register.</param>
    /// <param name="Missing">What the pack still needs and the app could not bring: saved in the folder.</param>
    public sealed record PackCreation(ServerConfig Config, IReadOnlyList<MissingFile> Missing);

    /// <summary>
    /// Creates a server out of a modpack: the loader and Minecraft version it pins, its mods and its
    /// configuration. The type and version in <paramref name="plan"/> are ignored; the pack decides.
    /// </summary>
    /// <param name="plan">The form: name, folder, memory, port and the rest stay the user's.</param>
    /// <param name="packPath">The <c>.mrpack</c> file.</param>
    /// <param name="index">What <see cref="Mrpack.Read"/> found in it.</param>
    /// <param name="log">Told what is happening, line by line.</param>
    /// <param name="ct">Cancels the downloads.</param>
    public async Task<PackCreation> CreateFromPackAsync(NewServerPlan plan, string packPath, MrpackIndex index,
        Action<string> log, CancellationToken ct = default)
    {
        var progress = new Progress<string>(log);
        Directory.CreateDirectory(plan.Folder);

        log(Localizer.Format("Msg_Resolving", index.GameVersion));
        var (_, all) = await _versions.GetVersionsAsync(ct);
        var version = all.FirstOrDefault(v => v.Id == index.GameVersion)
                      ?? throw new UserFacingException(Localizer.Format("Msg_PackVersionUnknownFmt", index.GameVersion));
        var details = await _versions.GetVersionDetailsAsync(version, ct);

        // The pack first: a mod that cannot be fetched should stop things before a loader is installed.
        using var staged = await _packs.StageAsync(packPath, index, plan.Folder, progress, ct);

        log(Localizer.Format("Msg_CheckingJava", version.Id, details.JavaMajor));
        var javaPath = await EnsureJavaOrSystemAsync(details.JavaMajor, progress, log,
            ex => Localizer.Format("Msg_JavaPrepareFail", details.JavaMajor, ErrorMessages.Describe(ex)));

        var installed = await _installer.InstallAsync(
            index.Type, plan.Folder, version.Id, details, javaPath, plan.MinRamGb, plan.MaxRamGb, progress,
            loaderVersion: string.IsNullOrEmpty(index.LoaderVersion) ? null : index.LoaderVersion, ct: ct);

        var typed = plan with { Type = index.Type, Version = version };
        WriteInitialFiles(typed, installed.JarFile, javaPath, log);

        staged.Commit();
        if (staged.Properties.Count > 0)
            new ServerPropertiesService().Update(Path.Combine(plan.Folder, "server.properties"),
                staged.Properties.ToDictionary(p => p.Key, p => p.Value));

        PendingFiles.Save(plan.Folder, staged.Missing);
        log(Localizer.Get("Msg_ServerCreated"));

        var config = ToConfig(typed, installed, javaPath);
        config.ModpackName = index.Name;
        config.ModpackVersion = index.VersionId;
        return new PackCreation(config, staged.Missing);
    }

    /// <summary>
    /// Creates a server around a copy of a single-player world. The original is only read.
    /// </summary>
    /// <remarks>
    /// The world goes in last, once there is a server to open it: whatever fails before leaves no world
    /// behind, and the exception keeps the caller from starting a server that would make a new, empty one.
    /// </remarks>
    /// <param name="plan">The form, already checked. Its seed is ignored: the world has its own.</param>
    /// <param name="source">The world's folder, or a <c>.zip</c> with it.</param>
    /// <param name="ownerIsOperator">Whether the player the world belongs to may use every command.</param>
    /// <param name="log">Told what is happening, line by line.</param>
    /// <param name="ct">Cancels the copy and the downloads.</param>
    /// <exception cref="UserFacingException">
    /// The world cannot be copied, the folder has one already, or the version is older than the world's.
    /// </exception>
    public async Task<ServerConfig> CreateFromWorldAsync(NewServerPlan plan, string source, bool ownerIsOperator,
        Action<string> log, CancellationToken ct = default)
    {
        if (ServerTypeCatalog.IsNative(plan.Type))
            throw new ArgumentException($"{plan.Type} cannot open a world made by the game", nameof(plan));
        // Before anything is written: a world already there is somebody's, and is never replaced.
        var target = WorldImporter.TargetIn(plan.Folder);

        var progress = new Progress<string>(log);
        Directory.CreateDirectory(plan.Folder);

        // The copy first: a world that is open or does not fit should stop things before a download.
        using var staged = await _worlds.StageAsync(source, plan.Folder, progress, ct);

        log(Localizer.Format("Msg_Resolving", plan.Version.Id));
        var details = await _versions.GetVersionDetailsAsync(plan.Version, ct);

        log(Localizer.Format("Msg_CheckingJava", plan.Version.Id, details.JavaMajor));
        var javaPath = await EnsureJavaOrSystemAsync(details.JavaMajor, progress, log,
            ex => Localizer.Format("Msg_JavaPrepareFail", details.JavaMajor, ErrorMessages.Describe(ex)));

        var installed = await _installer.InstallAsync(
            plan.Type, plan.Folder, plan.Version.Id, details, javaPath, plan.MinRamGb, plan.MaxRamGb, progress, ct: ct);
        RequireNotOlder(staged.World, plan, installed.JarFile);

        WriteInitialFiles(plan with { Seed = null }, installed.JarFile, javaPath, log);
        var properties = WorldSettings.ToProperties(staged.World, plan.Version.Id);
        properties[ServerPropertiesService.LevelNameKey] = Path.GetFileName(target);
        new ServerPropertiesService().Update(Path.Combine(plan.Folder, "server.properties"), properties);
        if (ownerIsOperator) WorldOwnerOperator.Add(plan.Folder, staged.World);

        await Task.Run(() => staged.Commit(target), CancellationToken.None);
        log(Localizer.Get("Msg_WorldCopied"));
        if (staged.World.OwnerData == OwnerData.Missing) log(Localizer.Get("Msg_WorldOwnerMissing"));
        log(Localizer.Get("Msg_ServerCreated"));
        return ToConfig(plan, installed, javaPath);
    }

    /// <summary>
    /// Creates a server that opens the player's own world where it is, instead of a copy of it.
    /// </summary>
    /// <remarks>
    /// The world is not written here, only read into a first backup, which is made whatever the server's
    /// backup settings are: from the first start on, a mistake is made on the player's own world.
    /// </remarks>
    /// <param name="plan">The form, already checked. Its seed is ignored: the world has its own.</param>
    /// <param name="worldFolder">The world's folder.</param>
    /// <param name="ownerIsOperator">Whether the player the world belongs to may use every command.</param>
    /// <param name="log">Told what is happening, line by line.</param>
    /// <param name="ct">Cancels the downloads and the backup.</param>
    /// <exception cref="UserFacingException">The world cannot be shared, or not with a server like this.</exception>
    public async Task<ServerConfig> CreateAroundWorldAsync(NewServerPlan plan, string worldFolder, bool ownerIsOperator,
        Action<string> log, CancellationToken ct = default)
    {
        // Read again and not taken from the form: it may have been played, or opened, since it was picked.
        var world = await Task.Run(() => SinglePlayerWorldReader.Read(worldFolder), ct);
        if ((world.ProblemText ?? SharedWorld.WhyNot(world, plan.Type, plan.Version.Id)) is { } refused)
            throw new UserFacingException(refused);
        WorldImporter.TargetIn(plan.Folder);   // a world already there would be left behind without a word

        var progress = new Progress<string>(log);
        Directory.CreateDirectory(plan.Folder);

        log(Localizer.Format("Msg_Resolving", plan.Version.Id));
        var details = await _versions.GetVersionDetailsAsync(plan.Version, ct);

        log(Localizer.Format("Msg_CheckingJava", plan.Version.Id, details.JavaMajor));
        var javaPath = await EnsureJavaOrSystemAsync(details.JavaMajor, progress, log,
            ex => Localizer.Format("Msg_JavaPrepareFail", details.JavaMajor, ErrorMessages.Describe(ex)));

        var installed = await _installer.InstallAsync(
            plan.Type, plan.Folder, plan.Version.Id, details, javaPath, plan.MinRamGb, plan.MaxRamGb, progress, ct: ct);
        RequireNotOlder(world, plan, installed.JarFile);

        WriteInitialFiles(plan with { Seed = null }, installed.JarFile, javaPath, log);
        var properties = WorldSettings.ToProperties(world, plan.Version.Id);
        properties[ServerPropertiesService.LevelNameKey] = SharedWorld.LevelNameFor(worldFolder);
        new ServerPropertiesService().Update(Path.Combine(plan.Folder, "server.properties"), properties);
        if (ownerIsOperator) WorldOwnerOperator.Add(plan.Folder, world);

        var config = ToConfig(plan, installed, javaPath);
        config.SharedWorldFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(worldFolder));
        if (await _backups.CreateBackupAsync(config, "manual", progress, ct: ct) is null)
            throw new UserFacingException(Localizer.Format("Shared_GoneFmt", worldFolder));

        log(Localizer.Get("Msg_ServerCreated"));
        return config;
    }

    /// <summary>
    /// The last check that the server is not older than the world, with the number the jar itself carries.
    /// </summary>
    private static void RequireNotOlder(SinglePlayerWorld world, NewServerPlan plan, string jarFile)
    {
        if (world.DataVersion is not { } format || string.IsNullOrEmpty(jarFile)) return;
        if (WorldVersionOrder.WorldFormatOf(Path.Combine(plan.Folder, jarFile)) is { } supported && supported < format)
            throw new UserFacingException(Localizer.Format("Msg_WorldOlderVersionFmt",
                world.VersionName ?? "?", plan.Version.Id));
    }

    /// <summary>
    /// Takes over a folder that already holds a server: nothing downloaded, nothing installed, nothing
    /// written but the port if it was changed and the EULA if the user accepted it here.
    /// </summary>
    /// <param name="form">What the form says about the folder.</param>
    /// <param name="found">What the folder turned out to contain.</param>
    /// <param name="port">The port chosen in the form.</param>
    /// <param name="version">The version picked, or null when Mojang's list does not know it.</param>
    /// <param name="writeEula">True only when the EULA box was there to tick and was ticked.</param>
    /// <param name="log">Told what is happening, line by line.</param>
    public async Task<ServerConfig> AdoptAsync(ExistingServerForm form, ServerDetection found, int port,
        MinecraftVersion? version, bool writeEula, Action<string> log)
    {
        if (found.Type == ServerType.Horizon)
            return await AdoptHorizonAsync(form, found, port, writeEula, log);

        if (found.Type == ServerType.Bedrock)
        {
            // It runs what is in the folder, with its own guests and settings: only the port is written.
            if (ExistingServer.ApplyPort(form.Folder, found.Port, port))
                log(Localizer.Format("Cs_ExistingPortWrittenFmt", port));
            return ExistingServer.ToConfig(form with { JavaPath = string.Empty }, found);
        }

        // The Java this Minecraft needs, as when creating — when the version is one Mojang's list
        // knows. Otherwise the start does it: it checks the Java every time anyway.
        var javaPath = version is { Url.Length: > 0 } known
            ? await EnsureJavaForExistingAsync(known, log)
            : "java";

        if (ExistingServer.ApplyPort(form.Folder, found.Port, port))
            log(Localizer.Format("Cs_ExistingPortWrittenFmt", port));

        // Only when the box was there to tick: a folder that had accepted it already is left alone.
        if (writeEula)
        {
            _creation.WriteEula(form.Folder);
            log(Localizer.Get("Cs_ExistingEulaWritten"));
        }

        return ExistingServer.ToConfig(form with { JavaPath = javaPath }, found);
    }

    /// <summary>
    /// Takes over a Horizon folder: the newest build is made ready and the folder's <c>server.toml</c>
    /// pointed at its game files, together with the port if it was changed. The world and the other
    /// settings stay as they are.
    /// </summary>
    private async Task<ServerConfig> AdoptHorizonAsync(ExistingServerForm form, ServerDetection found, int port,
        bool writeEula, Action<string> log)
    {
        var build = await _horizonBuild(new Progress<string>(log));

        var changes = new Dictionary<string, string>
        {
            [HorizonConfig.TomlPrefix + "engine.resources"] = build.Resources.Replace('\\', '/'),
        };
        if (found.Port != port) changes["server-port"] = port.ToString(CultureInfo.InvariantCulture);
        // One call, so a value Horizon refuses leaves the folder as it was.
        // Away from the caller's thread, the window's: it runs Horizon and waits for it.
        await Task.Run(() => _horizonWrite(form.Folder, changes, build.ServerProgram));
        log(Localizer.Format("Cs_ExistingHorizonBuildFmt", build.Tag));

        if (writeEula)
        {
            _creation.WriteEula(form.Folder);
            log(Localizer.Get("Cs_ExistingEulaWritten"));
        }

        var config = ExistingServer.ToConfig(form with { JavaPath = string.Empty }, found);
        config.ModLoaderVersion = build.Tag;
        config.GameVersion = build.GameVersion;
        return config;
    }

    private async Task<string> EnsureJavaForExistingAsync(MinecraftVersion version, Action<string> log)
    {
        try
        {
            var details = await _versions.GetVersionDetailsAsync(version);
            log(Localizer.Format("Msg_CheckingJava", version.Id, details.JavaMajor));
            return await _java.EnsureJavaAsync(details.JavaMajor, new Progress<string>(log));
        }
        catch (Exception ex)
        {
            log(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
            log(Localizer.Get("Msg_UseSystemJava"));
            return "java";
        }
    }

    /// <summary>The Java the version needs, or the one on the PATH when it cannot be prepared.</summary>
    private async Task<string> EnsureJavaOrSystemAsync(int major, IProgress<string> progress,
        Action<string> log, Func<Exception, string> describeFailure)
    {
        try
        {
            return await _java.EnsureJavaAsync(major, progress);
        }
        catch (Exception ex)
        {
            log(describeFailure(ex));
            log(Localizer.Get("Msg_UseSystemJava"));
            return "java";
        }
    }

    /// <summary>
    /// Creates a server that is its own executable. None of what a Java server needs applies: no
    /// Java to find, no EULA file, no run script built around <c>java -jar</c>, no
    /// <c>server.properties</c>. Its Minecraft version is whatever its release serves.
    /// </summary>
    private async Task<ServerConfig> CreateNativeAsync(NewServerPlan plan, IProgress<string> progress,
        Action<string> log)
    {
        var installed = await _installer.InstallAsync(
            plan.Type, plan.Folder, string.Empty, details: null, javaPath: string.Empty,
            plan.MinRamGb, plan.MaxRamGb, progress);

        // Pumpkin's Bedrock side binds 19132 unless told otherwise, and so does every Geyser server:
        // the one that starts second finds the port taken. Chosen here, with the others' ports in
        // view, so a server never starts out on a number that is already spoken for.
        var bedrockPort = new CrossplayService()
            .PickNativeBedrockPort(plan.OtherBedrockPorts ?? Array.Empty<int>());

        if (!PumpkinConfig.WriteInitial(plan.Folder, plan.Port, $"{plan.Name} - MC Server Launcher",
                plan.Seed, bedrockPort))
            log(Localizer.Get("Msg_PumpkinTomlKept"));

        log(Localizer.Get("Msg_ServerCreated"));
        return ToConfig(plan, installed, javaPath: string.Empty);
    }

    /// <summary>
    /// Creates a Bedrock server: Mojang's current build, and then its name, port, seed and who may
    /// join on top of the configuration that build comes with.
    /// </summary>
    private async Task<ServerConfig> CreateBedrockAsync(NewServerPlan plan, IProgress<string> progress,
        Action<string> log)
    {
        // Mojang asks for its terms to be accepted before the download, not at the first start.
        if (!plan.AcceptEula)
            throw new UserFacingException(Localizer.Get("Msg_BedrockEulaRequired"));

        var installed = await _installer.InstallBedrockAsync(plan.Folder, plan.BedrockPreview, progress);

        var changes = new Dictionary<string, string>
        {
            [BedrockServer.NameKey] = BedrockServer.SafeName(plan.Name),
            ["server-port"] = plan.Port.ToString(CultureInfo.InvariantCulture),
            [BedrockServer.GuestListKey] = plan.Guests is null ? "false" : "true",
        };
        var seed = plan.Seed?.Trim();
        if (!string.IsNullOrEmpty(seed))
        {
            if (ServerCreationService.WorldExists(plan.Folder)) log(Localizer.Get("Msg_SeedIgnoredWorldExists"));
            else changes["level-seed"] = seed;
        }
        new ServerPropertiesService().Update(Path.Combine(plan.Folder, "server.properties"), changes);

        if (plan.Guests is { } guests && !BedrockGuestList.WriteInitial(plan.Folder, guests))
            log(Localizer.Get("Msg_BedrockGuestsKept"));

        log(Localizer.Get("Msg_ServerCreated"));
        var config = ToConfig(plan, installed, javaPath: string.Empty);
        config.BedrockPreview = plan.BedrockPreview;
        return config;
    }

    /// <summary>
    /// Creates a Horizon server: the shared build and its game files first, then Horizon's own
    /// set-up writes the folder.
    /// </summary>
    private static async Task<ServerConfig> CreateHorizonAsync(NewServerPlan plan, IProgress<string> progress,
        Action<string> log)
    {
        // Never on the user's behalf: without the box ticked there is no server.
        if (!plan.AcceptEula)
            throw new UserFacingException(Localizer.Get("Msg_HorizonEulaRequired"));

        var horizon = new HorizonSetup();
        var build = await horizon.EnsureReadyAsync(progress);
        if (!await horizon.InitServerAsync(build, plan.Folder, plan.Port, $"{plan.Name} - MC Server Launcher",
                plan.Seed))
            log(Localizer.Get("Msg_HorizonTomlKept"));

        log(Localizer.Get("Msg_ServerCreated"));
        return ToConfig(plan, new ServerJarInstaller.InstallResult(HorizonInstall.ServerExecutableName,
            build.Tag, string.Empty, build.GameVersion), javaPath: string.Empty);
    }

    /// <summary>The files every new Java server starts with.</summary>
    private void WriteInitialFiles(NewServerPlan plan, string jarName, string javaPath, Action<string> log)
    {
        log(Localizer.Get("Msg_WritingEula"));
        _creation.WriteEula(plan.Folder);

        // Modern Forge ships its own run.bat (no single jar); only write ours when there is a jar.
        if (!string.IsNullOrEmpty(jarName))
            _creation.WriteRunBat(plan.Folder, plan.MinRamGb, plan.MaxRamGb, jarName, javaPath);

        var seed = plan.Seed?.Trim();
        if (!string.IsNullOrEmpty(seed) && ServerCreationService.WorldExists(plan.Folder))
            log(Localizer.Get("Msg_SeedIgnoredWorldExists"));
        _creation.WriteInitialProperties(plan.Folder, plan.Port, $"{plan.Name} - MC Server Launcher", seed);
    }

    private static ServerConfig ToConfig(NewServerPlan plan, ServerJarInstaller.InstallResult installed,
        string javaPath) => new()
        {
            Name = plan.Name,
            FolderPath = plan.Folder,
            JarFile = string.IsNullOrEmpty(installed.JarFile) ? "server.jar" : installed.JarFile,
            Type = plan.Type,
            MultiVersionEnabled = plan.MultiVersion,
            BedrockModContentEnabled = plan.Hydraulic,
            GameVersion = installed.GameVersion ?? plan.Version.Id,
            ModLoaderVersion = installed.LoaderVersion,
            ForgeArgs = installed.ForgeArgs,
            // "java" for a native server too: nothing runs it, and an empty path would only be one more
            // shape for whatever reads the field to get wrong.
            JavaPath = string.IsNullOrEmpty(javaPath) ? "java" : javaPath,
            MemoryMode = plan.Memory,
            MinRamGb = plan.MinRamGb,
            MaxRamGb = plan.MaxRamGb,
            // Not on Bedrock: the tunnels the app makes do not carry it, and the form does not ask.
            PlayitEnabled = plan.Playit && plan.Type != ServerType.Bedrock,
            CrossplayEnabled = plan.Crossplay && CrossplayService.CanEnable(plan.Type)
        };
}

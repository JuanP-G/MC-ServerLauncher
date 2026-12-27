using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// What the new-server form holds when Create is pressed. <c>Version</c> is the one picked in the list,
/// if any; <c>PackGameVersion</c> is the modpack's, when the server comes from one.
/// </summary>
public sealed record NewServerFields(
    string? Name,
    string? ParentFolder,
    ServerType Type,
    MinecraftVersion? Version,
    string? PackGameVersion,
    MemoryMode Memory,
    int MinRamGb,
    int MaxRamGb,
    int Port,
    string? Seed,
    bool MultiVersion,
    bool Hydraulic,
    bool Playit,
    bool AcceptEula,
    bool Crossplay,
    IReadOnlyList<string>? Guests = null,
    bool BedrockPreview = false);

/// <summary>What stands between a form and acting on it.</summary>
/// <param name="Plan">What to create; null when refused, and always null for a folder being taken over.</param>
/// <param name="Refusal">Why it cannot go on.</param>
/// <param name="Question">What to ask first: it goes on only on "yes".</param>
public sealed record NewServerCheck(NewServerPlan? Plan = null, string? Refusal = null, string? Question = null);

/// <summary>
/// What the new-server panel checks before anything is written, and in which order. The panel only
/// reads its controls and shows what comes back.
/// </summary>
public static class NewServerChecks
{
    /// <summary>
    /// Checks the form for a new server, so nothing is written to disk for one that cannot work.
    /// </summary>
    public static NewServerCheck CheckNew(NewServerFields form, IReadOnlySet<int> usedPorts,
        IReadOnlyList<int> usedBedrockPorts, Func<int, bool> isPortInUse, Func<int, bool>? isUdpPortInUse = null)
    {
        var bedrock = ServerTypeCatalog.IsBedrock(form.Type);
        var name = form.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name)) return Refuse("Msg_NameRequired");
        if (!Directory.Exists(form.ParentFolder)) return Refuse("Msg_FolderNotExistCreate");

        // A native server brings its Minecraft version with its release; there is none to pick.
        // A pack brings its own Minecraft version; the plan only carries it along.
        var version = form.PackGameVersion is { } packVersion ? new MinecraftVersion { Id = packVersion, Type = "release" }
            : ServerTypeCatalog.IsNative(form.Type) ? new MinecraftVersion { Id = string.Empty, Type = "release" }
            : form.Version;
        if (version is null) return Refuse("Msg_SelectVersion");

        if (form.Memory == MemoryMode.Manual && form.MaxRamGb < form.MinRamGb) return Refuse("Msg_RamMaxMin");

        // A Bedrock server listens on its number in TCP and in UDP, so it clashes with either kind.
        if (usedPorts.Contains(form.Port) || bedrock && usedBedrockPorts.Contains(form.Port))
            return new(Refusal: Localizer.Format("Msg_PortAssigned", form.Port));
        if (isPortInUse(form.Port) || bedrock && isUdpPortInUse?.Invoke(form.Port) == true)
            return new(Refusal: Localizer.Format("Msg_PortInUseOther", form.Port));

        // A guest list with nobody on it is a server its own owner cannot enter.
        if (bedrock && form.Guests is { Count: 0 }) return Refuse("Msg_BedrockNoGuests");

        var folder = TargetFolder(name, form.ParentFolder);

        // Refused rather than warned about: depending on which rule it breaks, the folder either
        // cannot be created at all or produces a server that installs fine and then exits on every
        // start without ever reaching the world.
        if (ServerNameRule.Check(folder, form.Type) is { } issue)
            return new(Refusal: Describe(issue, folder));

        var question = Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()
            ? Localizer.Format("Msg_FolderExists", folder)
            : null;

        return new(Question: question, Plan: new NewServerPlan(
            Name: name, Folder: folder, Type: form.Type, Version: version,
            Memory: form.Memory, MinRamGb: form.MinRamGb, MaxRamGb: form.MaxRamGb, Port: form.Port,
            Seed: form.Seed,
            MultiVersion: form.MultiVersion,
            Hydraulic: form.Hydraulic,
            Playit: form.Playit,
            AcceptEula: form.AcceptEula,
            Crossplay: form.Crossplay,
            OtherBedrockPorts: usedBedrockPorts,
            Guests: form.Guests,
            BedrockPreview: form.BedrockPreview));
    }

    /// <summary>Checks a folder about to be taken over, before anything in it is written.</summary>
    public static NewServerCheck CheckExisting(ExistingServerForm form, ServerDetection found, int port,
        IReadOnlySet<int> usedPorts, IEnumerable<string> registeredFolders, Func<int, bool> isPortInUse)
    {
        if (ExistingServer.Problem(form, found, registeredFolders) is { } problem) return Refuse(problem);

        if (usedPorts.Contains(port)) return new(Refusal: Localizer.Format("Msg_PortAssigned", port));

        // Only a port the user changed is checked against the system: the one the folder already
        // uses may well be busy because this very server is running outside the app right now.
        if (port != found.Port && isPortInUse(port))
            return new(Refusal: Localizer.Format("Msg_PortInUseOther", port));

        // A warning rather than a refusal, unlike when creating: the folder is already there and
        // already named, and whether it works is something its owner can see for themselves.
        return ServerNameRule.Check(form.Folder, form.Type) is { } issue
            ? new(Question: Describe(issue, form.Folder) + Environment.NewLine + Environment.NewLine
                            + Localizer.Get("Cs_ExistingAddAnyway"))
            : new();
    }

    /// <summary>
    /// The folder a new server would get: the name exactly as typed, under the parent; empty while
    /// either is missing.
    /// </summary>
    public static string TargetFolder(string? name, string? parent)
    {
        name = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(parent))
            return string.Empty;
        return Path.Combine(parent.Trim(), name);
    }

    /// <summary>Turns a rule violation into something worth reading, with the fix in it.</summary>
    public static string Describe(NameIssue issue, string folder) => issue.Kind switch
    {
        NameIssueKind.InvalidCharacter => Localizer.Format(
            "Msg_NameInvalidCharFmt", issue.Detail,
            ServerNameRule.Clean(Path.GetFileName(folder))),

        NameIssueKind.ReservedName => Localizer.Format(
            "Msg_NameReservedFmt", issue.Detail),

        NameIssueKind.TrailingDotOrSpace => Localizer.Get("Msg_NameTrailingDot"),

        NameIssueKind.ServerRejectsParentCharacter => Localizer.Format(
            "Msg_BukkitPathParentFmt", issue.Detail),

        _ => Localizer.Format("Msg_BukkitPathFmt", issue.Detail)
    };

    private static NewServerCheck Refuse(string key) => new(Refusal: Localizer.Get(key));
}

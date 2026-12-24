using System.IO.Compression;
using System.Text.Json;
using static McServerLauncher.Services.ContentManifest;

namespace McServerLauncher.Services;

/// <summary>What a <c>fabric.mod.json</c> says, for <see cref="ContentManifest"/>.</summary>
internal static class FabricManifestReader
{
    public static Manifest? Read(ZipArchive zip, string fileName)
    {
        var entry = zip.GetEntry("fabric.mod.json");
        if (entry is null) return null;

        using var stream = ZipEntryReader.Open(entry);
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        var provides = new List<string>();
        var ownId = root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
            ? id.GetString()
            : null;
        if (ownId is not null) provides.Add(ownId);

        var display = root.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String
            ? named.GetString()
            : null;

        // "provides" is how a mod says it also answers to another id — a fork standing in for the
        // original, or one jar carrying what used to be several. Ignoring it invents missing
        // dependencies for mods that are in fact perfectly satisfied.
        if (root.TryGetProperty("provides", out var alias) && alias.ValueKind == JsonValueKind.Array)
            provides.AddRange(alias.EnumerateArray()
                .Where(v => v.ValueKind == JsonValueKind.String)
                .Select(v => v.GetString()!));

        // "depends" only. "recommends" and "suggests" are the author's advice, and blocking a start
        // over advice would make the check something people turn off.
        var requires = new List<string>();
        if (root.TryGetProperty("depends", out var depends) && depends.ValueKind == JsonValueKind.Object)
            requires.AddRange(depends.EnumerateObject().Select(p => p.Name));

        var references = new List<string>(requires);
        foreach (var advice in new[] { "recommends", "suggests" })
            if (root.TryGetProperty(advice, out var block) && block.ValueKind == JsonValueKind.Object)
                references.AddRange(block.EnumerateObject().Select(p => p.Name));

        // "environment" is Fabric's own word for the side. The entrypoints are deliberately not
        // consulted as well: a jar with both a client and a server entrypoint is a jar that runs on
        // both, which is what the absence of an "environment" already says.
        var side = root.TryGetProperty("environment", out var env) && env.ValueKind == JsonValueKind.String
            ? env.GetString() switch
            {
                "*" => ContentSide.Both,
                "client" => ContentSide.Client,
                "server" => ContentSide.Server,
                _ => ContentSide.Unspecified
            }
            : ContentSide.Unspecified;

        return Build(fileName, provides, requires) with
        {
            Side = side,
            FromFabricJson = true,
            Id = Clean(ownId),
            Name = Clean(display),
            References = CleanList(references)
        };
    }
}

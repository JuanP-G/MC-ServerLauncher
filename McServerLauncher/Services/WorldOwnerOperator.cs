using System.Text.Json;
using System.Text.Json.Nodes;

namespace McServerLauncher.Services;

/// <summary>Makes the player a world belongs to an operator of the new server, before it first starts.</summary>
internal static class WorldOwnerOperator
{
    /// <summary>Every command, which is what a player with cheats had in their own world.</summary>
    private const int FullLevel = 4;

    /// <summary>Adds the owner to <c>ops.json</c>, keeping who was there. Does nothing without a name.</summary>
    /// <remarks>The name is only shown, the server goes by the id; but the file needs one.</remarks>
    public static void Add(string serverFolder, SinglePlayerWorld world)
    {
        if (world.Owner is not { } id || world.OwnerName is not { Length: > 0 } name) return;

        var path = PlayerFiles.PathOf(serverFolder, "ops.json");
        var ops = Existing(path);
        var uuid = id.ToString("D");
        if (ops.Any(o => (string?)o?["uuid"] == uuid)) return;

        ops.Add(new JsonObject
        {
            ["uuid"] = uuid,
            ["name"] = name,
            ["level"] = FullLevel,
            ["bypassesPlayerLimit"] = false
        });
        PlayerFiles.Write(path, ops.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static JsonArray Existing(string path)
    {
        if (!File.Exists(path)) return new JsonArray();
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonArray ?? new JsonArray();
        }
        catch (JsonException)
        {
            return new JsonArray();   // the server would not read it either, and starts a new one
        }
    }
}

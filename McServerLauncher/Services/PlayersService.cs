using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>Somebody banned: why, when a reason was given, and since when, when the date can be read.</summary>
public sealed record PlayerBan(string Name, string? Reason, DateTime? SinceUtc);

/// <summary>
/// Reads the player lists the server stores in JSON files, and changes them while it is stopped:
/// ops.json (operators), banned-players.json (banned) and usercache.json (known).
/// </summary>
public class PlayersService
{
    /// <summary>Indented like the server's own, and with names and reasons readable instead of escaped.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public List<string> ReadOps(string folder) => ReadNames(PlayerFiles.PathOf(folder, "ops.json"));
    public List<string> ReadBanned(string folder) => ReadBans(folder).Select(b => b.Name).ToList();
    public List<string> ReadKnown(string folder) => ReadNames(PlayerFiles.PathOf(folder, "usercache.json"));

    /// <summary>Who is banned and why, by name.</summary>
    public List<PlayerBan> ReadBans(string folder) =>
        ReadEntries(PlayerFiles.PathOf(folder, "banned-players.json"), (name, e) =>
        {
            var why = TextOf(e, "reason");
            return new PlayerBan(name, string.IsNullOrWhiteSpace(why) || why == DefaultBanReason ? null : why,
                DateTimeOffset.TryParse(TextOf(e, "created"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
                    out var since) ? since.UtcDateTime : null);
        }).DistinctBy(b => b.Name, StringComparer.OrdinalIgnoreCase).OrderBy(b => b.Name).ToList();

    private static string? TextOf(JsonElement e, string property) =>
        e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<string> ReadNames(string path) => ReadEntries(path, (name, _) => name)
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

    private static List<T> ReadEntries<T>(string path, Func<string, JsonElement, T> read)
    {
        var list = new List<T>();
        if (!File.Exists(path)) return list;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                    list.Add(read(name, e));
            }
        }
        catch
        {
            // corrupt or in-use file: return whatever we have
        }
        return list;
    }

    /// <summary>The UUID usercache.json has for <paramref name="name"/>, or null.</summary>
    public string? UuidOf(string folder, string name)
    {
        var path = PlayerFiles.PathOf(folder, "usercache.json");
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.TryGetProperty("name", out var n)
                    && string.Equals(n.GetString(), name, StringComparison.OrdinalIgnoreCase)
                    && e.TryGetProperty("uuid", out var u))
                    return u.GetString();
            }
        }
        catch
        {
            // corrupt or in-use file: no UUID, and so no statistics
        }
        return null;
    }

    /// <summary>
    /// Removes a player (by name) from banned-players.json. Returns true if any was removed.
    /// </summary>
    /// <exception cref="UserFacingException">The file could not be read, understood or replaced.</exception>
    public bool Unban(string folder, string name) =>
        Edit(folder, "banned-players.json", list => RemoveNamed(list, name));

    /// <summary>Takes a player (by name) out of ops.json. Returns true if any was removed.</summary>
    /// <exception cref="UserFacingException">The file could not be read, understood or replaced.</exception>
    public bool Deop(string folder, string name) =>
        Edit(folder, "ops.json", list => RemoveNamed(list, name));

    /// <summary>Writes a player into ops.json, for a server that is not running to do it itself.</summary>
    /// <param name="folder">The server's folder.</param>
    /// <param name="name">Their name, for people to read.</param>
    /// <param name="uuid">Who they are, which is what the server goes by.</param>
    /// <param name="level">How much they may do, 1 to 4: the server's <c>op-permission-level</c>.</param>
    /// <returns>False when they were an operator already, which is left as it is.</returns>
    /// <exception cref="UserFacingException">The file could not be read, understood or replaced.</exception>
    public bool Op(string folder, string name, string uuid, int level) =>
        Edit(folder, "ops.json", list => AddUnlessThere(list, uuid, new JsonObject
        {
            ["uuid"] = uuid,
            ["name"] = name,
            ["level"] = level,
            ["bypassesPlayerLimit"] = false
        }));

    /// <summary>Writes a player into banned-players.json, for a server that is not running to do it itself.</summary>
    /// <returns>False when they were banned already, which is left as it is.</returns>
    /// <remarks>
    /// The date is the one part the servers do not agree on, and it matters: Pumpkin gives up on the
    /// whole list, and starts with nobody banned, when one date is not written its way.
    /// </remarks>
    /// <exception cref="UserFacingException">The file could not be read, understood or replaced.</exception>
    public bool Ban(string folder, string name, string uuid, string? reason, DateTime utcNow) =>
        Edit(folder, "banned-players.json", list => AddUnlessThere(list, uuid, new JsonObject
        {
            ["uuid"] = uuid,
            ["name"] = name,
            ["created"] = utcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                + (PumpkinConfig.IsServerFolder(folder) ? "+00:00" : " +0000"),
            ["source"] = "Server",
            ["expires"] = "forever",
            ["reason"] = string.IsNullOrWhiteSpace(reason) ? DefaultBanReason : reason
        }));

    /// <summary>What Minecraft itself writes when nobody gives a reason.</summary>
    private const string DefaultBanReason = "Banned by an operator.";

    private static bool RemoveNamed(JsonArray list, string name)
    {
        var toRemove = list.Where(x => string.Equals(x?["name"]?.GetValue<string>(), name,
            StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var node in toRemove) list.Remove(node);
        return toRemove.Count > 0;
    }

    private static bool AddUnlessThere(JsonArray list, string uuid, JsonObject entry)
    {
        if (list.Any(x => string.Equals(x?["uuid"]?.GetValue<string>(), uuid, StringComparison.OrdinalIgnoreCase)))
            return false;
        list.Add(entry);
        return true;
    }

    /// <summary>
    /// Changes one of the lists and writes it back if <paramref name="change"/> says it did something.
    /// </summary>
    /// <remarks>
    /// Edited as JSON rather than through a class of ours, so what a server writes in an entry and the
    /// app does not know is still there afterwards. A list that cannot be understood is an error and
    /// not an empty one: writing over it would lift every ban in it.
    /// </remarks>
    private static bool Edit(string folder, string fileName, Func<JsonArray, bool> change)
    {
        var path = PlayerFiles.PathOf(folder, fileName);
        try
        {
            var text = File.Exists(path) ? File.ReadAllText(path) : "";
            var list = string.IsNullOrWhiteSpace(text) ? new JsonArray()
                : JsonNode.Parse(text) as JsonArray ?? throw new JsonException(fileName + " is not a list");
            if (!change(list)) return false;

            Directory.CreateDirectory(PlayerFiles.FolderOf(folder));   // Pumpkin's data/ before its first start
            PlayerFiles.Write(path, list.ToJsonString(JsonOptions));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or JsonException or InvalidOperationException)
        {
            throw new UserFacingException(Localizer.Format("Msg_ListUnreadableFmt", fileName), ex);
        }
    }
}

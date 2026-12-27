using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// The people a Bedrock server lets in: <c>allowlist.json</c>, by their Xbox name.
/// </summary>
/// <remarks>
/// <para>
/// Written by name only. The server fills in each account's identifier the first time that person
/// joins, which is also how its own <c>allowlist add</c> writes them, and what it has filled in is
/// kept when somebody else is added or removed.
/// </para>
/// <para>
/// <b>Only while the server is stopped.</b> Running, the file is the server's, and it is asked with the
/// commands here instead.
/// </para>
/// </remarks>
internal static class BedrockGuestList
{
    /// <summary>Longer than any Xbox name, counting the number some of them end in.</summary>
    internal const int MaxNameLength = 32;

    private const string NameField = "name";

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// A name as it can be put on the list, or null when it is not one: nothing typed, too long, or
    /// with a quote or a line break, which would end the console command it goes into.
    /// </summary>
    internal static string? CleanName(string? typed)
    {
        var name = typed?.Trim() ?? string.Empty;
        return name.Length is > 0 and <= MaxNameLength && !name.Any(c => c == '"' || c == '\\' || char.IsControl(c))
            ? name
            : null;
    }

    /// <summary>What to type in the console of a running server to let somebody in.</summary>
    internal static string AddCommand(string name) => $"allowlist add \"{name}\"";

    /// <summary>What to type in the console of a running server to take somebody off the list.</summary>
    internal static string RemoveCommand(string name) => $"allowlist remove \"{name}\"";

    /// <summary>The names on the list, in its order; empty when there is no list or it cannot be read.</summary>
    internal static IReadOnlyList<string> Read(string folder)
    {
        try
        {
            return Entries(folder).Select(NameOf).OfType<string>().ToList();
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            Safe.Note("Bedrock", "the guest list could not be read", ex);
            return [];
        }
    }

    /// <summary>The account of each guest who has joined, by name; the server is who fills them in.</summary>
    internal static IReadOnlyDictionary<string, string> ReadAccounts(string folder)
    {
        var accounts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var entry in Entries(folder))
                if (NameOf(entry) is { } name && entry!["xuid"] is JsonValue value && value.TryGetValue(out string? xuid)
                    && BedrockPermissions.IsAccount(xuid))
                    accounts[name] = xuid;
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            Safe.Note("Bedrock", "the guests' accounts could not be read", ex);
        }
        return accounts;
    }

    /// <summary>
    /// Writes the list of a new server; nothing when the folder already has one with people in it.
    /// </summary>
    /// <returns>Whether the list was written.</returns>
    internal static bool WriteInitial(string folder, IEnumerable<string> names)
    {
        try
        {
            if (Entries(folder).Count > 0) return false;
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return false;   // somebody's list, damaged: not the app's to replace
        }

        var list = new JsonArray();
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase)) list.Add(Entry(name));
        Write(folder, list);
        return true;
    }

    /// <summary>Puts somebody on the list. Nothing when they are on it already.</summary>
    /// <exception cref="UserFacingException">The file is there and is not a list.</exception>
    internal static void Add(string folder, string name)
    {
        var list = EntriesToChange(folder);
        if (list.Any(e => Matches(e, name))) return;
        list.Add(Entry(name));
        Write(folder, list);
    }

    /// <summary>Takes somebody off the list.</summary>
    /// <exception cref="UserFacingException">The file is there and is not a list.</exception>
    internal static void Remove(string folder, string name)
    {
        var list = EntriesToChange(folder);
        foreach (var entry in list.Where(e => Matches(e, name)).ToList()) list.Remove(entry);
        Write(folder, list);
    }

    private static JsonArray EntriesToChange(string folder)
    {
        try
        {
            return Entries(folder);
        }
        catch (JsonException)
        {
            // Overwriting it would let out, or in, everybody it named.
            throw new UserFacingException(Localizer.Format("Msg_BedrockGuestsUnreadableFmt",
                BedrockServer.GuestListFile));
        }
    }

    /// <remarks>The server leaves the file saying <c>null</c> once the last guest is removed.</remarks>
    private static JsonArray Entries(string folder)
    {
        var path = Path.Combine(folder, BedrockServer.GuestListFile);
        if (!File.Exists(path)) return [];
        var text = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(text)) return [];
        return JsonNode.Parse(text) switch
        {
            null => [],
            JsonArray list => list,
            _ => throw new JsonException("The guest list is not a list."),
        };
    }

    private static bool IsUnreadable(Exception ex) =>
        ex is JsonException or IOException or UnauthorizedAccessException;

    private static string? NameOf(JsonNode? entry) =>
        entry is JsonObject person && person[NameField] is JsonValue name && name.TryGetValue(out string? text)
            ? text
            : null;

    private static bool Matches(JsonNode? entry, string name) =>
        string.Equals(NameOf(entry), name, StringComparison.OrdinalIgnoreCase);

    private static JsonObject Entry(string name) => new() { ["ignoresPlayerLimit"] = false, [NameField] = name };

    private static void Write(string folder, JsonArray list) =>
        AtomicTextFile.WriteIfChanged(Path.Combine(folder, BedrockServer.GuestListFile), list.ToJsonString(Format));
}

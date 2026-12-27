using System.Text.Json;
using System.Text.Json.Nodes;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>What somebody may do on a Bedrock server, from less to more.</summary>
public enum BedrockPermission
{
    /// <summary>Only look.</summary>
    Visitor,

    /// <summary>Play and build.</summary>
    Member,

    /// <summary>Use commands as well.</summary>
    Operator
}

/// <summary>
/// What each account may do on a Bedrock server: <c>permissions.json</c>, by the account's number (XUID)
/// and with no names in it.
/// </summary>
/// <remarks>
/// Unlike the guest list, the server's manual lets this file be changed while it runs, as long as it is
/// told with <see cref="ReloadCommand"/> afterwards.
/// </remarks>
internal static class BedrockPermissions
{
    internal const string FileName = "permissions.json";

    /// <summary>What a new player may do: <c>default-player-permission-level</c>.</summary>
    internal const string DefaultKey = "default-player-permission-level";

    internal const string ReloadCommand = "permission reload";

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    /// <summary>What to type for somebody connected: the only ones the server's own commands reach.</summary>
    internal static string SetCommand(string name, BedrockPermission permission) => permission switch
    {
        BedrockPermission.Operator => $"op \"{name}\"",
        _ => $"permission set \"{name}\" {NameOf(permission)}"
    };

    /// <summary>What a new player may do on a server with these properties.</summary>
    internal static BedrockPermission DefaultOf(IReadOnlyDictionary<string, string> props) =>
        props.TryGetValue(DefaultKey, out var text) && Parse(text) is { } level ? level : BedrockPermission.Member;

    /// <summary>What each account was given, by its number; empty when there is no list or it cannot be read.</summary>
    internal static IReadOnlyDictionary<string, BedrockPermission> Read(string folder)
    {
        var found = new Dictionary<string, BedrockPermission>(StringComparer.Ordinal);
        try
        {
            foreach (var entry in Entries(folder))
                if (AccountOf(entry) is { } account && Parse(TextOf(entry, "permission")) is { } level)
                    found[account] = level;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Safe.Note("Bedrock", "the players' permissions could not be read", ex);
        }
        return found;
    }

    /// <summary>Gives an account a permission, leaving everybody else's as it is.</summary>
    /// <exception cref="UserFacingException">The file is there and is not a list.</exception>
    internal static void Set(string folder, string account, BedrockPermission permission)
    {
        JsonArray list;
        try
        {
            list = Entries(folder);
        }
        catch (JsonException)
        {
            // Writing over it would take away what everybody else in it may do.
            throw new UserFacingException(Localizer.Format("Msg_BedrockPermissionsUnreadableFmt", FileName));
        }

        foreach (var old in list.Where(e => AccountOf(e) == account).ToList()) list.Remove(old);
        list.Add(new JsonObject { ["permission"] = NameOf(permission), ["xuid"] = account });
        AtomicTextFile.WriteIfChanged(Path.Combine(folder, FileName), list.ToJsonString(Format));
    }

    /// <summary>Whether a text is an account's number.</summary>
    internal static bool IsAccount(string? text) =>
        text is { Length: >= 1 and <= 20 } && text.All(char.IsAsciiDigit);

    private static JsonArray Entries(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) return [];
        var text = AtomicTextFile.Read(path);
        if (string.IsNullOrWhiteSpace(text)) return [];
        return JsonNode.Parse(text) switch
        {
            null => [],
            JsonArray list => list,
            _ => throw new JsonException("The permissions are not a list."),
        };
    }

    private static string? AccountOf(JsonNode? entry) =>
        TextOf(entry, "xuid") is { } account && IsAccount(account) ? account : null;

    private static string? TextOf(JsonNode? entry, string field) =>
        entry is JsonObject o && o[field] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static string NameOf(BedrockPermission permission) => permission switch
    {
        BedrockPermission.Visitor => "visitor",
        BedrockPermission.Operator => "operator",
        _ => "member"
    };

    private static BedrockPermission? Parse(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "visitor" => BedrockPermission.Visitor,
        "member" => BedrockPermission.Member,
        "operator" => BedrockPermission.Operator,
        _ => null
    };
}

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Manages a server's whitelist.json file (list of allowed players).
/// Each entry has uuid + name. It resolves the UUID from Mojang (online mode) or computes it
/// offline when the server does not use official accounts.
/// </summary>
public class WhitelistService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly PlayerUuids _uuids = new();

    /// <summary>One line of whitelist.json, whose keys are the lower-case ones Minecraft reads.</summary>
    private sealed class Entry
    {
        [JsonPropertyName("uuid")]
        public string Uuid { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }

    private static string PathOf(string folder) => PlayerFiles.PathOf(folder, "whitelist.json");

    /// <summary>Returns the names of the players in the whitelist.</summary>
    public List<string> ReadNames(string folder)
    {
        List<Entry> entries;
        try { entries = ReadEntries(folder); }
        catch (UserFacingException) { return new List<string>(); } // only shown: nothing is written from it
        // Once each: an offline server can have the same name under two UUIDs (see AddAsync).
        return entries.Select(e => e.Name).Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The entries of the list; none when there is no file or it is empty.</summary>
    /// <exception cref="UserFacingException">
    /// The file is there and could not be read or understood. Returning an empty list instead made
    /// the next change write a list with that one player and nobody else.
    /// </exception>
    private static List<Entry> ReadEntries(string folder)
    {
        var path = PathOf(folder);
        if (!File.Exists(path)) return new List<Entry>();
        try
        {
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return new List<Entry>();
            return JsonSerializer.Deserialize<List<Entry>>(json) ?? new List<Entry>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new UserFacingException(Localizer.Format("Msg_ListUnreadableFmt", "whitelist.json"), ex);
        }
    }

    private static void WriteEntries(string folder, List<Entry> entries)
        => PlayerFiles.Write(PathOf(folder), JsonSerializer.Serialize(entries, JsonOptions));

    /// <summary>Adds a player to whitelist.json (resolving their UUID). Does not duplicate.</summary>
    /// <remarks>
    /// Without official accounts the name is not enough to say they are in: the server goes by the UUID
    /// it makes out of the name, and "whitelist add Ana" typed in its console can have written the one
    /// Mojang has for somebody else called ANA. That entry is left alone, because behind a proxy it
    /// may be the right one, and Ana's own goes in beside it.
    /// </remarks>
    public async Task AddAsync(string folder, string name, bool onlineMode, CancellationToken ct = default)
    {
        var entries = ReadEntries(folder);
        if (IsIn(entries, name, onlineMode)) return;

        var uuid = await _uuids.ResolveAsync(name, onlineMode, ct);
        if (uuid is null)
            throw new UserFacingException(
                Localizer.Format("Msg_PlayerNotFoundMojang", name));

        entries = ReadEntries(folder); // the file may have changed while Mojang was answering
        if (IsIn(entries, name, onlineMode)) return;
        entries.Add(new Entry { Uuid = uuid, Name = name });
        WriteEntries(folder, entries);
    }

    private static bool IsIn(List<Entry> entries, string name, bool onlineMode) => onlineMode
        ? entries.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        : entries.Any(e => e.Uuid.Equals(PlayerUuids.Offline(name), StringComparison.OrdinalIgnoreCase));

    /// <summary>Removes a player (by name) from whitelist.json.</summary>
    public void Remove(string folder, string name)
    {
        var entries = ReadEntries(folder);
        var before = entries.Count;
        entries.RemoveAll(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (entries.Count != before)
            WriteEntries(folder, entries);
    }
}

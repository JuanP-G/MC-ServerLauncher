using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>
/// Which UUID a player's name stands for: what the server's lists are really kept by, the name in them
/// being only for people to read.
/// </summary>
public class PlayerUuids
{
    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(15));

    private readonly Func<string, CancellationToken, Task<string?>> _askMojang;

    /// <param name="askMojang">Who answers for a real account; Mojang itself unless a test says otherwise.</param>
    public PlayerUuids(Func<string, CancellationToken, Task<string?>>? askMojang = null) =>
        _askMojang = askMojang ?? AskMojangAsync;

    /// <summary>The UUID a server would give somebody of this name, or null when there is no such account.</summary>
    /// <param name="name">A Java name.</param>
    /// <param name="onlineMode">Whether the server checks accounts with Mojang.</param>
    /// <param name="ct">Stops waiting for Mojang.</param>
    public async Task<string?> ResolveAsync(string name, bool onlineMode, CancellationToken ct = default) =>
        onlineMode ? await _askMojang(name, ct) : Offline(name);

    /// <summary>
    /// The same, for somebody who may already have been on the server: what it knew them by comes first.
    /// </summary>
    /// <param name="name">Their name, a Bedrock player's included.</param>
    /// <param name="onlineMode">Whether the server checks accounts with Mojang.</param>
    /// <param name="known">The UUIDs the server or the app has seen for this name, best first.</param>
    /// <param name="ct">Stops waiting for Mojang.</param>
    /// <remarks>
    /// It is the only way to name a Bedrock player, whose UUID nobody outside the server can work out,
    /// and it needs no network. One left over from when the server did not check accounts is no longer
    /// who joins under that name, so it does not count once it does.
    /// </remarks>
    public async Task<string?> ResolveAsync(string name, bool onlineMode, IEnumerable<string?> known,
        CancellationToken ct = default)
    {
        foreach (var uuid in known)
            if (Guid.TryParse(uuid, out var id) && !(onlineMode && IsOffline(id)))
                return id.ToString("D");
        return PlayerNames.IsValid(name) ? await ResolveAsync(name, onlineMode, ct) : null;
    }

    /// <summary>Offline UUID (same as Java: UUID v3 of "OfflinePlayer:&lt;name&gt;").</summary>
    public static string Offline(string name)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x30); // version 3
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80); // variant
        return Dash(Convert.ToHexString(hash).ToLowerInvariant());
    }

    private static bool IsOffline(Guid id) => id.ToString("N")[12] == '3';

    /// <summary>Resolves the (dashed) UUID of a name via the Mojang API. Null if it doesn't exist.</summary>
    private static async Task<string?> AskMojangAsync(string name, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(
            $"https://api.mojang.com/users/profiles/minecraft/{Uri.EscapeDataString(name)}",
            HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode) return null;

        var json = await AppHttp.ReadCappedStringAsync(resp.Content, AppHttp.MaxApiBytes, ct);
        if (string.IsNullOrWhiteSpace(json)) return null;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("id", out var idEl)) return null;

        var id = idEl.GetString();
        return string.IsNullOrEmpty(id) ? null : Dash(id);
    }

    /// <summary>Converts a 32-hex UUID into the dashed 8-4-4-4-12 format.</summary>
    private static string Dash(string hex32)
    {
        hex32 = hex32.Replace("-", "").ToLowerInvariant();
        if (hex32.Length != 32) return hex32;
        return $"{hex32[..8]}-{hex32[8..12]}-{hex32[12..16]}-{hex32[16..20]}-{hex32[20..]}";
    }
}

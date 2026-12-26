using System.Globalization;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>An advancement a player has, and when they got it.</summary>
public sealed record EarnedAdvancement(string Id, DateTime AtUtc);

/// <summary>Reads the advancements a player has earned out of the server's own file.</summary>
public static class PlayerAdvancements
{
    /// <summary>The ones they have, newest first; none when there is no file or it cannot be read.</summary>
    public static IReadOnlyList<EarnedAdvancement> Read(string serverFolder, string? uuid)
    {
        foreach (var path in PlayerDataFiles.Of(serverFolder, uuid, PlayerDataKind.Advancements))
            if (Parse(PlayerDataFiles.ReadText(path)) is { Count: > 0 } earned) return earned;
        return [];
    }

    internal static IReadOnlyList<EarnedAdvancement> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var earned = new List<EarnedAdvancement>();
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                // Every recipe learnt is an advancement too, to the game and to nobody else. So are the
                // roots, which only open a page of the advancements screen.
                if (entry.Name.Contains(":recipes/", StringComparison.Ordinal)
                    || entry.Name.EndsWith("/root", StringComparison.Ordinal)
                    || entry.Value.ValueKind != JsonValueKind.Object
                    || !entry.Value.TryGetProperty("done", out var done) || done.ValueKind != JsonValueKind.True
                    || !entry.Value.TryGetProperty("criteria", out var criteria)
                    || criteria.ValueKind != JsonValueKind.Object) continue;

                // Done when the last of what it asks for was.
                var at = criteria.EnumerateObject().Select(c => When(c.Value)).Max();
                if (at is { } when) earned.Add(new EarnedAdvancement(entry.Name, when));
            }
            return earned.OrderByDescending(e => e.AtUtc).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>"2026-06-26 18:45:11 +0200", as Minecraft writes it.</summary>
    private static DateTime? When(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(),
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at.UtcDateTime : null;
}

using System.Net.Http;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>
/// Reads what a running Bedrock server tells the clients that ask about it, on its own TCP port.
/// </summary>
/// <remarks>
/// Asked for its protocol number, which is written nowhere else: it changes with the version, and
/// while the server sleeps the app answers in its place with the same one
/// (<see cref="NetherNetWakeListener"/>). Captured from 1.26.71.1:
/// <code>
/// GET /v1/join
/// {"name":"Mine","protocol":2259,"version":"1.26.71","level":"Bedrock level","players":0,"maxPlayers":10,"gameType":0}
/// </code>
/// </remarks>
internal static class BedrockStatus
{
    private const long MaxBytes = 64 * 1024;

    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(5));

    /// <summary>The protocol of the server on <paramref name="port"/> of this machine, or null when it does not say.</summary>
    internal static async Task<int?> ProtocolAsync(int port, CancellationToken ct = default)
    {
        try
        {
            return ParseProtocol(await AppHttp.GetStringCappedAsync(Http, $"http://127.0.0.1:{port}/v1/join", MaxBytes, ct));
        }
        catch (Exception ex)
        {
            // Another transport, or a version that answers otherwise: the usual number is told instead.
            Safe.Note("Bedrock", "the server's protocol could not be read", ex);
            return null;
        }
    }

    /// <summary>The number in the answer, or null when there is none that makes sense.</summary>
    internal static int? ParseProtocol(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("protocol", out var protocol)
                && protocol.ValueKind == JsonValueKind.Number && protocol.TryGetInt32(out var number) && number > 0
                    ? number
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

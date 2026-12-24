using System.Text;
using System.Text.Json;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>One request to Playit's API with a key, however that key has to be presented.</summary>
internal static class PlayitTransport
{
    private const string BaseUrl = "https://api.playit.gg";
    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(20));

    // Auth schemes tried in order. The per-user agent secret key authenticates as "agent-key"; a
    // legacy account write key as "Api-Key" (with "Agent-Key" as a last resort). Only auth errors
    // fall through to the next scheme; any other API error propagates immediately.
    private static readonly string[] AuthSchemes = { "agent-key", "Api-Key", "Agent-Key" };

    /// <summary>
    /// POSTs trying each auth scheme in <see cref="AuthSchemes"/> until one is not rejected for auth
    /// reasons. Works for both the agent secret key (agent-key) and a legacy write key (Api-Key).
    /// </summary>
    public static async Task<JsonElement> PostAsync(string path, string key, string body,
        CancellationToken ct)
    {
        PlayitApiException? firstAuthError = null;
        foreach (var scheme in AuthSchemes)
        {
            // A read-only refusal means the key was understood and is simply not allowed to change
            // anything: presenting it another way cannot help. Every other refusal tries the next.
            try { return await SendAsync(path, $"{scheme} {key}", body, ct); }
            catch (PlayitApiException ex) when (ex.IsAuthError
                && !ex.IsReadOnlyRefusal)
            { firstAuthError ??= ex; }
        }
        // The first refusal, not the last: the later schemes are fallbacks for other kinds of key, and
        // what they say ("InvalidHeader") is about how the key was sent, not about the key.
        throw firstAuthError ?? new PlayitApiException("auth", Localizer.Get("Msg_PlayitAuthFail"));
    }

    private static async Task<JsonElement> SendAsync(string path, string authValue, string body,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path);
        req.Headers.TryAddWithoutValidation("Authorization", authValue);
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        var json = await AppHttp.ReadCappedStringAsync(resp.Content, AppHttp.MaxApiBytes, ct);

        if (PlayitReplies.ErrorFrom(json) is { } error) throw error;

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("data").Clone();
    }
}

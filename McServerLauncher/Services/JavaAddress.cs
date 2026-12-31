using System.Globalization;
using System.Net;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>From a Java address as people write it to the host and port a client would connect to.</summary>
public static class JavaAddress
{
    private static readonly HttpClient Http = AppHttp.Create(Timeout.InfiniteTimeSpan);

    /// <summary>
    /// Where a Java address really points: <c>host:port</c> as written, or the
    /// <c>_minecraft._tcp</c> SRV record, which is how Playit's domains carry their port.
    /// </summary>
    /// <remarks>
    /// .NET has no SRV lookup of its own, so it is asked of Cloudflare's DNS over HTTPS — the same
    /// provider the speed test already talks to. Without an answer the game's default port is what
    /// a client would try, so it is what is tried here.
    /// </remarks>
    public static async Task<(string Host, int Port)> ResolveJavaAsync(string address,
        CancellationToken ct = default)
    {
        var text = address.Trim();

        // Not an address at all: it is tried as it is, and fails like any host that does not exist,
        // rather than testing a port nobody wrote.
        if (!TrySplitAddress(text, out var host, out var written)) return (text, 25565);
        if (written is { } port) return (host, port);

        // An address with no name has no SRV record either.
        if (IPAddress.TryParse(host, out _)) return (host, 25565);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                "https://cloudflare-dns.com/dns-query" +
                $"?name=_minecraft._tcp.{Uri.EscapeDataString(host)}&type=SRV");
            request.Headers.Accept.ParseAdd("application/dns-json");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await Http.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var json = await AppHttp.ReadCappedStringAsync(response.Content, AppHttp.MaxApiBytes, cts.Token);
            if (ParseSrv(json) is { } srv) return srv;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // No answer is no SRV record: fall through to the default port.
        }
        return (host, 25565);
    }

    /// <summary>Whether somebody could type <paramref name="text"/> in the game: not a link, no spaces.</summary>
    public static bool IsAddress(string text) =>
        !text.Any(ch => char.IsWhiteSpace(ch) || ch is '/' or '\\' or '@') && TrySplitAddress(text, out _, out _);

    /// <summary>
    /// Splits <c>host</c>, <c>host:port</c>, <c>[v6]</c>, <c>[v6]:port</c> or a bare IPv6 address (which
    /// has no port: its colons are part of it). False when what follows a colon is not a port.
    /// </summary>
    internal static bool TrySplitAddress(string text, out string host, out int? port)
    {
        host = text;
        port = null;
        if (text.Length == 0) return false;

        if (text[0] == '[')
        {
            var close = text.IndexOf(']');
            if (close < 0) return false;
            host = text[1..close];
            var rest = text[(close + 1)..];
            if (rest.Length == 0) return host.Length > 0;
            return rest[0] == ':' && TryPort(rest[1..], out port) && host.Length > 0;
        }

        var colons = text.Count(ch => ch == ':');
        if (colons == 0) return true;
        if (colons > 1) return IPAddress.TryParse(text, out _);   // a bare IPv6 address

        var at = text.IndexOf(':');
        host = text[..at];
        return host.Length > 0 && TryPort(text[(at + 1)..], out port);
    }

    private static bool TryPort(string text, out int? port)
    {
        port = null;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            || value is < 1 or > 65535) return false;
        port = value;
        return true;
    }

    /// <summary>The target of the first SRV answer in a DNS-over-HTTPS JSON reply.</summary>
    internal static (string Host, int Port)? ParseSrv(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("Answer", out var answers)) return null;
            foreach (var answer in answers.EnumerateArray())
            {
                if (!answer.TryGetProperty("type", out var type) || type.GetInt32() != 33) continue;
                // "priority weight port target."
                var parts = answer.GetProperty("data")
                    .GetString()?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts is { Length: 4 } && TryPort(parts[2], out var port))
                    return (parts[3].TrimEnd('.'), port!.Value);
            }
        }
        catch (Exception) { /* not the reply expected */ }
        return null;
    }
}

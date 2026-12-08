using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>
/// What Playit Premium costs, asked of Playit each time the app runs so a change of price shows up
/// by itself. The question is public: it is sent with no key and nothing about the account.
/// </summary>
public static class PlayitPremium
{
    private const string PricesUrl = "https://api.playit.gg/shop/prices";
    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(10));
    private static Price? _known;

    /// <summary>A price in hundredths of <paramref name="Currency"/>.</summary>
    public sealed record Price(string Currency, int Monthly)
    {
        public string Text
        {
            get
            {
                var amount = (Monthly / 100m).ToString(Monthly % 100 == 0 ? "0" : "0.00", CultureInfo.CurrentCulture);
                return Currency switch
                {
                    "EUR" => amount + " €",
                    "USD" => "US$" + amount,
                    "GBP" => "£" + amount,
                    "BRL" => "R$" + amount,
                    "AUD" => "A$" + amount,
                    _ => amount + " " + Currency,
                };
            }
        }
    }

    /// <summary>The monthly price, or null when Playit does not say. Never a made-up figure.</summary>
    public static async Task<Price?> TryGetAsync(CancellationToken ct = default)
    {
        if (_known is not null) return _known;
        try
        {
            using var body = new StringContent("{}", Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(PricesUrl, body, ct);
            if (!response.IsSuccessStatusCode) return null;
            var json = await AppHttp.ReadCappedStringAsync(response.Content, AppHttp.MaxApiBytes, ct);
            using var doc = JsonDocument.Parse(json);
            return _known = Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// Picks Premium's monthly price in the currency Playit guesses for this connection, else in
    /// euros. Internal so a test can pin the shape of the reply.
    /// </summary>
    internal static Price? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("prices", out var list) || list.ValueKind != JsonValueKind.Array)
            return null;

        var offers = new List<Price>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("product", out var p) && p.ValueKind == JsonValueKind.String
                && p.GetString() == "playit-premium"
                && item.TryGetProperty("currency", out var c) && c.ValueKind == JsonValueKind.String
                && item.TryGetProperty("monthly", out var m) && m.ValueKind == JsonValueKind.Number
                && m.TryGetInt32(out var monthly) && monthly > 0)
                offers.Add(new Price(c.GetString()!, monthly));
        }

        var guess = data.TryGetProperty("currency_guess", out var g) && g.ValueKind == JsonValueKind.String
            ? g.GetString() : null;
        return offers.FirstOrDefault(o => o.Currency == guess) ?? offers.FirstOrDefault(o => o.Currency == "EUR");
    }
}

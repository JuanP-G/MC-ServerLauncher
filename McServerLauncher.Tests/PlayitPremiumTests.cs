using System.Text.Json;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>The price of Premium as read from Playit's public list.</summary>
public class PlayitPremiumTests
{
    private static PlayitPremium.Price? Parse(string guess)
    {
        using var doc = JsonDocument.Parse("""
            {"status":"success","data":{"currency_guess":"GUESS","prices":[
              {"product":"custom-domain","currency":"EUR","monthly":100},
              {"product":"playit-premium","currency":"USD","monthly":350},
              {"product":"playit-premium","currency":"EUR","monthly":300}]}}
            """.Replace("GUESS", guess));
        return PlayitPremium.Parse(doc.RootElement);
    }

    [Theory]
    [InlineData("USD", "USD", 350)]
    [InlineData("EUR", "EUR", 300)]
    [InlineData("JPY", "EUR", 300)]
    public void TheGuessedCurrencyElseEuros(string guess, string currency, int monthly) =>
        Assert.Equal(new PlayitPremium.Price(currency, monthly), Parse(guess));

    [Fact]
    public void AReplyItCannotReadGivesNoPrice()
    {
        using var doc = JsonDocument.Parse("""{"status":"fail","data":"nope"}""");
        Assert.Null(PlayitPremium.Parse(doc.RootElement));
    }
}

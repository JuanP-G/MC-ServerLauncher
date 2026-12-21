using System.Globalization;
using System.Net;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

public class StoreDetailTests
{
    [Theory]
    [InlineData(999, "999")]
    [InlineData(1000, "1K")]
    [InlineData(999_949, "999.9K")]
    [InlineData(999_950, "1M")]
    [InlineData(999_999, "1M")]
    public void ACountNeverReadsAThousandThousands(long value, string shown)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { Assert.Equal(shown, ModDetailsViewModel.FormatCount(value)); }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    private sealed class NotFound : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
    }

    [Fact]
    public async Task AVersionPaperDoesNotHaveIsNoBuild() =>
        Assert.Null(await new PaperService(new HttpClient(new NotFound())).GetLatestBuildAsync("1.0"));
}

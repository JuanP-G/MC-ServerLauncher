using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

public class ChecksumAndCancelTests
{
    [Theory]
    [InlineData("0a1b2c", "0a1b2c")]
    [InlineData("0a1b2c\n", "0a1b2c")]
    [InlineData("0a1b2c  forge-1.21.1-installer.jar\n", "0a1b2c")]
    [InlineData("0a1b2c *forge-installer.jar", "0a1b2c")]
    [InlineData("  \n", null)]
    public void TheHashIsReadFromEitherFormOfChecksumFile(string file, string? hash) =>
        Assert.Equal(hash, ModLoaderService.HashIn(file));

    [Fact]
    public async Task CancellingIsNotTakenForBeingOffline()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ModrinthService().GetVersionsByHashAsync(new[] { "ab12" }, cancelled.Token));
    }
}

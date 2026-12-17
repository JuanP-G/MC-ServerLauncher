using System.IO.Compression;
using System.Text;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Input nobody should have to trust: a version with a minus sign, a log file with an odd name, an
/// address that is not host:port, a string whose length is a lie, a command with a line break.
/// </summary>
public class ParsingLowsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mcsl-parsing-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temporary folder */ }
    }

    // --- Versions ---

    [Theory]
    [InlineData("1.-1")]
    [InlineData("-1.21")]
    [InlineData("1. 21")]
    [InlineData("+1.21")]
    public void AVersionThatIsNotPlainNumbersCannotBeComparedAndIsRefused(string version) =>
        Assert.False(MinecraftRange.Satisfies(version, ">=1.0"));

    // --- The server's old logs ---

    private string ServerWithLogs(params (string File, string Line)[] logs)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "srv", "logs")).FullName;
        foreach (var (file, line) in logs)
        {
            using var fs = File.Create(Path.Combine(dir, file));
            using var gz = new GZipStream(fs, CompressionLevel.Fastest);
            gz.Write(Encoding.UTF8.GetBytes(line + "\n"));
        }
        return Path.GetDirectoryName(dir)!;
    }

    private PlayerHistoryStore Store() =>
        new(Path.Combine(_root, "history"), () => new PlayerHistorySettings(), () => DateTime.UtcNow);

    // A log from ten days ago: the history keeps 90 days, so a fixed date would one day fall outside it.
    private static string RecentLog => $"{DateTime.UtcNow.AddDays(-10):yyyy-MM-dd}-1.log.gz";

    private const string AliceJoins = "[10:05:00] [Server thread/INFO]: Alice joined the game";

    [Theory]
    [InlineData("2026-09-18-99999999999.log.gz")]   // a number that does not fit
    [InlineData("2026-00-01-1.log.gz")]             // a day that does not exist
    [InlineData("2026-02-30-1.log.gz")]
    public void ALogWhoseNameOnlyLooksLikeOneIsSkippedAndTheRestIsStillRead(string odd)
    {
        var server = ServerWithLogs((RecentLog, AliceJoins), (odd, AliceJoins));
        using var store = Store();

        PlayerLogImporter.ImportOnce(server, store, serverRunning: true);

        Assert.NotNull(store.Get("Alice"));
        Assert.True(store.Imported);
    }

    [Fact]
    public void ADamagedArchiveKeepsWhatWasReadBeforeTheDamage()
    {
        // Enough lines that cutting the file in two leaves a good first half.
        var lines = string.Join("\n", Enumerable.Range(0, 3000)
            .Select(i => $"[10:05:00] [Server thread/INFO]: P{i:D4}x joined the game"));
        var server = ServerWithLogs((RecentLog, lines));
        var path = Path.Combine(server, "logs", RecentLog);
        var bytes = File.ReadAllBytes(path);
        // Garbage over the middle of the archive: it reads as far as it can, then breaks.
        Array.Fill(bytes, (byte)0xFF, bytes.Length / 2, 64);
        File.WriteAllBytes(path, bytes);
        using var store = Store();

        var read = PlayerLogImporter.ImportOnce(server, store, serverRunning: true);

        Assert.InRange(read, 1, 2999);   // what came before the damage, and not more
        Assert.NotNull(store.Get("P0000x"));
        Assert.True(store.Imported);
    }

    // --- Addresses ---

    [Theory]
    [InlineData("play.example.org", "play.example.org", null)]
    [InlineData("play.example.org:25570", "play.example.org", 25570)]
    [InlineData("[::1]:25570", "::1", 25570)]
    [InlineData("[2001:db8::1]", "2001:db8::1", null)]
    [InlineData("2001:db8::1", "2001:db8::1", null)]   // all of it is the address
    public void AnAddressIsSplitWhereThePortIs(string text, string host, int? port)
    {
        Assert.True(ConnectionProbe.TrySplitAddress(text, out var gotHost, out var gotPort));
        Assert.Equal(host, gotHost);
        Assert.Equal(port, gotPort);
    }

    [Theory]
    [InlineData("host:0")]
    [InlineData("host:70000")]
    [InlineData("host:-1")]
    [InlineData("host:abc")]
    [InlineData("host:")]
    [InlineData(":25565")]
    [InlineData("[::1")]
    [InlineData("[::1]x")]
    [InlineData("a:b:c")]
    [InlineData("")]
    public void WhatFollowsAColonThatIsNotAPortIsNotAnAddress(string text) =>
        Assert.False(ConnectionProbe.TrySplitAddress(text, out _, out _));

    [Theory]
    [InlineData("2001:db8::1", "2001:db8::1", 25565)]
    [InlineData("[::1]:25570", "::1", 25570)]
    [InlineData("host:70000", "host:70000", 25565)]   // not tried as another port
    public async Task TheTunnelAddressIsResolvedWithoutAskingDnsForWhatIsNoName(string text, string host, int port) =>
        Assert.Equal((host, port), await ConnectionProbe.ResolveJavaAsync(text));

    [Fact]
    public void AnSrvAnswerWithAPortThatIsNoPortIsNotFollowed() =>
        Assert.Null(ConnectionProbe.ParseSrv(
            """{"Answer":[{"type":33,"data":"0 5 70000 host.example.net."}]}"""));

    // --- A string whose length is a lie ---

    [Fact]
    public void AStringLongerThanThePacketIsRefusedBeforeAnythingIsAllocated()
    {
        using var packet = new MemoryStream();
        ConnectionProbe.WriteVarInt(packet, int.MaxValue);
        packet.Write(new byte[] { 1, 2, 3 });
        packet.Position = 0;

        Assert.Throws<InvalidDataException>(() => ConnectionProbe.ReadString(packet));
    }

    [Fact]
    public void AStringThatFitsIsRead()
    {
        using var packet = new MemoryStream();
        var text = Encoding.UTF8.GetBytes("hola");
        ConnectionProbe.WriteVarInt(packet, text.Length);
        packet.Write(text);
        packet.Position = 0;

        Assert.Equal("hola", ConnectionProbe.ReadString(packet));
    }

    // --- A command with a line break ---

    [Theory]
    [InlineData("say hi", "say hi")]
    [InlineData("say a\nop b", "say a op b")]
    [InlineData("say a\r\nop b", "say a  op b")]
    [InlineData("say a\rop b", "say a op b")]
    public void ACommandIsOneLine(string command, string sent) =>
        Assert.Equal(sent, ServerProcessManager.OneLine(command));

    [Fact]
    public async Task ACommandWithALineBreakReachesTheServerAsOneLine()
    {
        if (OperatingSystem.IsWindows()) return;   // the stand-in server is `cat`

        var script = Path.Combine(_root, "echo.sh");
        File.WriteAllText(script, "#!/bin/sh\ncat\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        using var manager = new ServerProcessManager();
        var echoed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<string>();
        manager.OutputReceived += (line, _) =>
        {
            lock (seen) seen.Add(line);
            if (line.StartsWith("say a ", StringComparison.Ordinal)) echoed.TrySetResult(line);
        };
        manager.Start(new ServerConfig { Name = "eco", FolderPath = _root, Type = ServerType.Pumpkin, JarFile = "echo.sh" });
        try
        {
            manager.SendCommand("say a\nop b");

            Assert.Equal("say a op b", await echoed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            lock (seen) Assert.DoesNotContain("op b", seen);
        }
        finally
        {
            try { manager.CurrentProcess?.Kill(entireProcessTree: true); } catch { /* gone */ }
        }
    }
}

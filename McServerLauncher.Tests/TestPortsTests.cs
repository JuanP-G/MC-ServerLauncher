using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace McServerLauncher.Tests;

/// <summary>What the tests that need a free port rely on (<see cref="TestPorts"/>).</summary>
/// <remarks>Runs alone because it lets ports go and expects them free: see <see cref="RakNetWakeListenerTests"/>.</remarks>
[Collection(PortReleaseCollection.Name)]
public class TestPortsTests
{
    [Fact]
    public void NoPortIsGivenTwiceAndNoneIsOneTheSystemHandsOut()
    {
        var given = new int[200];
        Parallel.For(0, given.Length, i => given[i] = TestPorts.Next());

        Assert.Equal(given.Length, given.Distinct().Count());
        Assert.All(given, port => Assert.InRange(port, TestPorts.First, TestPorts.Last));
        Assert.True(TestPorts.Last < 32768);   // where Linux starts; Windows does at 49152
    }

    /// <summary>
    /// Each address on its own: on Windows a socket on one of them does not stop another from opening
    /// the same port on all of them, so a check that only tries that calls it free.
    /// </summary>
    [Theory]
    [InlineData("0.0.0.0", ProtocolType.Tcp)]
    [InlineData("127.0.0.1", ProtocolType.Tcp)]
    [InlineData("::", ProtocolType.Tcp)]
    [InlineData("::1", ProtocolType.Tcp)]
    [InlineData("0.0.0.0", ProtocolType.Udp)]
    [InlineData("127.0.0.1", ProtocolType.Udp)]
    [InlineData("::", ProtocolType.Udp)]
    [InlineData("::1", ProtocolType.Udp)]
    public void APortSomebodyHoldsIsNotFree(string address, ProtocolType protocol)
    {
        var on = IPAddress.Parse(address);
        if (on.AddressFamily == AddressFamily.InterNetworkV6 && !Socket.OSSupportsIPv6) return;

        var port = TestPorts.Next();
        using (var holder = new Socket(on.AddressFamily,
            protocol == ProtocolType.Tcp ? SocketType.Stream : SocketType.Dgram, protocol))
        {
            holder.Bind(new IPEndPoint(on, port));
            if (protocol == ProtocolType.Tcp) holder.Listen();

            Assert.False(TestPorts.IsFree(port));
        }

        Assert.True(TestPorts.IsFree(port));
    }

    /// <summary>
    /// No test asks the system for a port, closes it and goes on using the number: that was written
    /// in a dozen classes, and it is what made them fail now and then.
    /// </summary>
    [Fact]
    public void NoTestKeepsTheNumberOfAPortItClosed()
    {
        var own = new[] { "TestPorts.cs", "TestPortsTests.cs" };
        var folder = Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher.Tests");

        var copies = Directory.EnumerateFiles(folder, "*.cs")
            .Where(file => !own.Contains(Path.GetFileName(file)))
            .Where(file => ClosedPort().IsMatch(File.ReadAllText(file)))
            .Select(Path.GetFileName);

        Assert.Empty(copies);
    }

    /// <summary>Reading the port and closing the socket next, or a helper of its own that finds one.</summary>
    private static Regex ClosedPort() => new(
        @"LocalEnd[Pp]oint!?\)\.Port;\s*\w+\.(Stop|Dispose|Close)\(\)|static int (Free|Unused)\w*Port\(");
}

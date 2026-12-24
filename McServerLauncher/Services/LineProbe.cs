using System.Diagnostics;
using System.Net.Sockets;

namespace McServerLauncher.Services;

/// <summary>How fast bytes went one way.</summary>
/// <param name="Mbps">Megabits per second, over the whole transfer.</param>
/// <param name="PeakBytesPerSecond">The best quarter of a second, in bytes per second.</param>
/// <param name="Bytes">How many bytes went, in all.</param>
/// <param name="Elapsed">How long they took.</param>
public sealed record Throughput(double Mbps, double PeakBytesPerSecond, long Bytes, TimeSpan Elapsed)
{
    public static readonly Throughput None = new(0, 0, 0, TimeSpan.Zero);
}

/// <summary>
/// How this machine's internet line does: a bare TCP round trip, and a download and an upload to
/// time it.
/// </summary>
/// <remarks>
/// The speed test uses Cloudflare's public endpoints (<c>speed.cloudflare.com</c>, the ones its own
/// web test calls). No account and no key; what is sent up is random bytes.
/// </remarks>
public static class LineProbe
{
    public const string SpeedHost = "speed.cloudflare.com";
    public const string LatencyHost = "1.1.1.1";

    private static readonly HttpClient Http = AppHttp.Create(Timeout.InfiniteTimeSpan);

    /// <summary>How long a TCP connection takes to open: one round trip, and nothing else.</summary>
    public static async Task<double?> TcpRoundTripAsync(string host, int port, TimeSpan timeout,
        CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient { NoDelay = true };
            var watch = Stopwatch.StartNew();
            await client.ConnectAsync(host, port, cts.Token);
            return watch.Elapsed.TotalMilliseconds;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Downloads up to <paramref name="bytes"/>, for at most <paramref name="limit"/>.</summary>
    public static async Task<Throughput> DownloadAsync(long bytes, TimeSpan limit,
        CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limit);
        var meter = new Meter();
        try
        {
            using var response = await Http.GetAsync($"https://{SpeedHost}/__down?bytes={bytes}",
                HttpCompletionOption.ResponseHeadersRead, cts.Token);
            response.EnsureSuccessStatusCode();
            await using var body = await response.Content.ReadAsStreamAsync(cts.Token);
            var buffer = new byte[64 * 1024];
            meter.Start();
            int read;
            while ((read = await body.ReadAsync(buffer, cts.Token)) > 0) meter.Add(read);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // The time ran out, or the line failed: what arrived until then is the measurement,
            // and nothing at all reads as none.
        }
        return meter.Result();
    }

    /// <summary>
    /// Uploads up to <paramref name="bytes"/> of random data, for at most <paramref name="limit"/>.
    /// </summary>
    public static async Task<Throughput> UploadAsync(long bytes, TimeSpan limit,
        CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limit);
        var meter = new Meter();
        try
        {
            using var content = new MeteredContent(bytes, meter);
            using var response = await Http.PostAsync($"https://{SpeedHost}/__up", content, cts.Token);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // The time ran out, or the line failed: what went up until then is the measurement.
        }
        return meter.Result();
    }

    /// <summary>Counts bytes as they go, and remembers the best quarter of a second.</summary>
    private sealed class Meter
    {
        private readonly Stopwatch _watch = new();
        private long _windowStartBytes;
        private TimeSpan _windowStart;
        private double _peak;

        public long Bytes { get; private set; }

        public void Start()
        {
            if (!_watch.IsRunning) _watch.Start();
        }

        public void Add(int count)
        {
            Start();
            Bytes += count;
            var now = _watch.Elapsed;
            var span = now - _windowStart;
            if (span < TimeSpan.FromMilliseconds(250)) return;
            _peak = Math.Max(_peak, (Bytes - _windowStartBytes) / span.TotalSeconds);
            (_windowStart, _windowStartBytes) = (now, Bytes);
        }

        public Throughput Result()
        {
            var elapsed = _watch.Elapsed;
            if (Bytes == 0 || elapsed <= TimeSpan.Zero) return Throughput.None;
            var average = Bytes / elapsed.TotalSeconds;
            return new Throughput(average * 8 / 1_000_000, Math.Max(_peak, average), Bytes, elapsed);
        }
    }

    /// <summary>A body of random bytes that reports each chunk to the meter as it is sent.</summary>
    private sealed class MeteredContent(long length, Meter meter) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream,
            System.Net.TransportContext? context)
        {
            var chunk = new byte[64 * 1024];
            Random.Shared.NextBytes(chunk);
            meter.Start();
            for (long sent = 0; sent < length;)
            {
                var n = (int)Math.Min(chunk.Length, length - sent);
                await stream.WriteAsync(chunk.AsMemory(0, n));
                sent += n;
                meter.Add(n);
            }
        }

        protected override bool TryComputeLength(out long len)
        {
            len = length;
            return true;
        }
    }
}

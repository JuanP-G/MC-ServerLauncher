using System.Diagnostics;

namespace McServerLauncher.Services;

/// <summary>
/// Computes CPU usage (%) and RAM (MB) of a process, sampling the CPU time
/// between consecutive calls.
/// </summary>
public class ProcessStatsService
{
    private TimeSpan _lastCpuTime;
    private DateTime _lastSample = DateTime.UtcNow;

    /// <summary>One sample of a running server's cost, as the status cards show it.</summary>
    /// <param name="CpuPercent">CPU since the previous sample, normalised across cores, so 100 means every
    /// core of the machine busy.</param>
    /// <param name="RamMb">Working set in MB.</param>
    /// <param name="Uptime">How long this run has lasted.</param>
    /// <param name="PrivateMb">Memory only this process holds, in MB (see <see cref="ProcessMemory"/>).
    /// The working set when the system will not say.</param>
    public record Stats(double CpuPercent, long RamMb, TimeSpan Uptime, long PrivateMb = 0);

    /// <summary>Resets the sampling (when switching process/server).</summary>
    public void Reset()
    {
        _lastCpuTime = TimeSpan.Zero;
        _lastSample = DateTime.UtcNow;
    }

    /// <summary>
    /// Takes a sample of the process stats. Returns null if the process no longer exists.
    /// </summary>
    /// <param name="process">The server's process.</param>
    /// <param name="engineName">The name of a child that does the work, counted with it; null for none.</param>
    public Stats? Sample(Process? process, string? engineName = null)
    {
        if (process is null)
            return null;

        try
        {
            process.Refresh();
            if (process.HasExited)
                return null;

            var now = DateTime.UtcNow;
            var cpuTime = process.TotalProcessorTime;
            using var engine = engineName is null ? null : ChildProcess.Find(process.Id, engineName);
            if (engine is not null) cpuTime += engine.TotalProcessorTime;

            var wallMs = (now - _lastSample).TotalMilliseconds;
            var cpuMs = (cpuTime - _lastCpuTime).TotalMilliseconds;

            double cpuPercent = 0;
            if (wallMs > 0 && _lastCpuTime > TimeSpan.Zero)
                cpuPercent = cpuMs / (wallMs * Environment.ProcessorCount) * 100.0;

            _lastCpuTime = cpuTime;
            _lastSample = now;

            var ramMb = process.WorkingSet64 / (1024 * 1024);
            var uptime = now - process.StartTime.ToUniversalTime();

            var privateMb = ProcessMemory.PrivateMb(process) ?? ramMb;
            if (engine is not null)
            {
                var engineMb = engine.WorkingSet64 / (1024 * 1024);
                ramMb += engineMb;
                privateMb += ProcessMemory.PrivateMb(engine) ?? engineMb;
            }

            return new Stats(Math.Clamp(cpuPercent, 0, 100), ramMb, uptime, privateMb);
        }
        catch
        {
            return null;
        }
    }
}

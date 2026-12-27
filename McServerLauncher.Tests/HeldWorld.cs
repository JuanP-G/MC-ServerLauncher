using System.Diagnostics;

namespace McServerLauncher.Tests;

/// <summary>
/// Holds a world's <c>session.lock</c> the way Minecraft does while the world is open, until disposed.
/// </summary>
/// <remarks>
/// On Windows another handle of this process is enough. On Linux a process never competes with itself for
/// a lock, so there it is Python that takes it, with the same <c>fcntl</c> lock as Java's
/// <c>FileChannel.tryLock()</c>: held from here, a test would pass, or fail, without the lock being seen.
/// macOS is left out, since the app cannot ask there either.
/// </remarks>
internal sealed class HeldWorld : IDisposable
{
    private const string Holder =
        "import fcntl, sys; f = open(sys.argv[1], 'r+b'); fcntl.lockf(f, fcntl.LOCK_EX); print('held', flush=True); sys.stdin.read()";

    private readonly FileStream? _handle;
    private readonly Process? _process;

    public HeldWorld(string world)
    {
        var path = Path.Combine(world, "session.lock");
        if (OperatingSystem.IsMacOS()) return;
        if (!OperatingSystem.IsLinux())
        {
            _handle = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            _handle.Lock(0, long.MaxValue);
            return;
        }

        var game = new ProcessStartInfo("python3") { RedirectStandardInput = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "-c", Holder, path }) game.ArgumentList.Add(argument);
        _process = Process.Start(game)!;
        if (_process.StandardOutput.ReadLine() != "held") throw new InvalidOperationException("python3 could not lock " + path);
    }

    public void Dispose()
    {
        _handle?.Dispose();
        if (_process is null) return;
        using (_process)
        {
            _process.StandardInput.Close();   // the end of its input is what it waits for
            if (!_process.WaitForExit(10_000)) _process.Kill();
        }
    }
}

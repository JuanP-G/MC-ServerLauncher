using System.Diagnostics;
using System.Text;

namespace McServerLauncher.Services;

/// <summary>
/// Runs a short external command and collects what it printed, within a deadline that holds.
/// </summary>
/// <remarks>
/// <para>
/// The helpers this replaces read standard output to its end and only then called
/// <c>WaitForExit(5000)</c>. Reading to the end already waits for the process to finish, so the
/// five seconds never applied: a <c>systemctl start</c> waiting on a polkit prompt, or anything else
/// that hangs, held its caller for as long as it liked. And reading one stream to the end before the
/// other can deadlock a process that fills the second one's buffer first.
/// </para>
/// <para>
/// Here both streams are read at once and the deadline is real: past it the process tree is killed
/// and the result says so with an exit code of -1.
/// </para>
/// <para>
/// The reading is under the same deadline. A stream ends when the last process that has it open
/// closes it, not when the command ends, so a child the command left behind could hold the caller
/// for good. Oracle's <c>java</c> launcher can do it: it creates the real Java suspended, and if the
/// launcher dies before waking it, that Java stays there with the output open. The command did end,
/// so its exit code and what was printed are returned all the same.
/// </para>
/// <para>
/// Each stream is read on a thread of its own, not on the pool: with the pool busy, the output of a
/// command that took a tenth of a second has arrived eight seconds later, and a deadline on that
/// would turn a good answer into none.
/// </para>
/// </remarks>
public static class ProcessRunner
{
    /// <summary>
    /// What a command left behind. <c>ExitCode</c> is -1 when it could not run or ran out of time.
    /// With any other code the text is all the command printed, but may lack what a child it left behind
    /// would have printed after the deadline.
    /// </summary>
    public readonly record struct Result(int ExitCode, string Output, string Error);

    /// <summary>
    /// The least the reading gets once the command has ended, for one that ends right at its deadline:
    /// what it printed is already there, and only has to be picked up.
    /// </summary>
    private static readonly TimeSpan LeastReading = TimeSpan.FromMilliseconds(500);

    /// <summary>Runs <paramref name="file"/> with <paramref name="arguments"/>. Never throws.</summary>
    public static Result Run(string file, IEnumerable<string> arguments, TimeSpan timeout)
    {
        try
        {
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in arguments) psi.ArgumentList.Add(argument);

            var clock = Stopwatch.StartNew();
            using var p = Process.Start(psi);
            if (p is null) return new Result(-1, string.Empty, string.Empty);

            var output = new StreamCollector(p.StandardOutput);
            var error = new StreamCollector(p.StandardError);

            if (!p.WaitForExit((int)timeout.TotalMilliseconds))
            {
                KillTree(p);
                return new Result(-1, string.Empty, string.Empty);
            }

            var left = timeout - clock.Elapsed;
            if (left < LeastReading) left = LeastReading;
            if (!Task.WaitAll([output.Finished, error.Finished], left))
                KillTree(p);   // on Windows this still finds the child; elsewhere it no longer has a parent to be found by

            return new Result(p.ExitCode, output.Text, error.Text);
        }
        catch
        {
            return new Result(-1, string.Empty, string.Empty);
        }
    }

    private static void KillTree(Process p)
    {
        try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
    }

    /// <summary>
    /// Reads a stream to its end on its own thread, and can say what has arrived before the end does.
    /// </summary>
    /// <remarks>
    /// It closes the stream itself, when the reading ends: nobody waits for it past the deadline, and
    /// a read that is under way cannot be interrupted.
    /// </remarks>
    private sealed class StreamCollector
    {
        private readonly StringBuilder _text = new();

        public StreamCollector(StreamReader reader) => Finished = Task.Factory.StartNew(() => Read(reader),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        /// <summary>Done when the stream has ended. Never fails.</summary>
        public Task Finished { get; }

        /// <summary>What has been read so far.</summary>
        public string Text
        {
            get { lock (_text) return _text.ToString(); }
        }

        private void Read(StreamReader reader)
        {
            try
            {
                using (reader)
                {
                    var buffer = new char[4096];
                    int read;
                    while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                        lock (_text) _text.Append(buffer, 0, read);
                }
            }
            catch { /* a stream that breaks ends there: what was read is kept */ }
        }
    }
}

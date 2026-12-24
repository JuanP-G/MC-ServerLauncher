using System.Diagnostics;
using System.Threading.Channels;

namespace McServerLauncher.Services;

/// <summary>
/// The standard input of one server process: what it is told, queued and written in order.
/// </summary>
/// <remarks>
/// Writing to the pipe on the caller's thread froze the window when a JVM stopped reading, since the
/// pipe's buffer is finite. Here nobody waits unless they ask to, with <see cref="WriteAsync"/>.
/// </remarks>
internal sealed class ServerCommandPipe
{
    /// <summary>One line for the server's console, and who is waiting to know it was written.</summary>
    private sealed record StdinLine(string Text, TaskCompletionSource? Written = null);

    private readonly ChannelWriter<StdinLine> _lines;

    /// <summary>Starts writing to <paramref name="process"/>, which has its input redirected.</summary>
    public ServerCommandPipe(Process process)
    {
        var queue = Channel.CreateUnbounded<StdinLine>(new UnboundedChannelOptions { SingleReader = true });
        _lines = queue.Writer;
        _ = PumpAsync(process, queue.Reader);
    }

    /// <summary>Queues a command and returns at once. Dropped if the pipe is closed.</summary>
    public void Send(string command) => _lines.TryWrite(new StdinLine(OneLine(command)));

    /// <summary>
    /// Queues a command behind whatever is already there, and completes once it has been written.
    /// Fails if it could not be.
    /// </summary>
    /// <exception cref="InvalidOperationException">The pipe is closed.</exception>
    public Task WriteAsync(string command)
    {
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_lines.TryWrite(new StdinLine(OneLine(command), written)))
            throw new InvalidOperationException("The server's input is closed.");
        return written.Task;
    }

    /// <summary>Closes the queue: the process is gone or going.</summary>
    public void Close() => _lines.TryComplete();

    /// <summary>A command with its line breaks turned into spaces: one command, never two.</summary>
    /// <remarks>
    /// The server reads its input a line at a time, so a break inside a command would run what follows
    /// it as a command of its own: a name or a pasted text with <c>\n</c> in it was a way to type
    /// <c>op</c> into the console. Every caller goes through here.
    /// </remarks>
    internal static string OneLine(string command) =>
        command.Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>
    /// The one writer to the server's input: lines go out in the order they were queued, each
    /// flushed, and whoever waits for one is told how it went.
    /// </summary>
    private static async Task PumpAsync(Process process, ChannelReader<StdinLine> lines)
    {
        try
        {
            await foreach (var line in lines.ReadAllAsync())
            {
                try
                {
                    await process.StandardInput.WriteLineAsync(line.Text);
                    await process.StandardInput.FlushAsync();
                    line.Written?.TrySetResult();
                }
                catch (Exception ex)
                {
                    line.Written?.TrySetException(ex);
                    throw;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The server went away under us, so there is nobody left to tell. Whoever was waiting for
            // a line has been told; the ones queued behind it are dropped with the process.
        }
    }
}

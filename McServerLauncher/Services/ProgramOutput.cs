using System.Text;

namespace McServerLauncher.Services;

/// <summary>
/// Reads what a program that stays open prints, line by line, on a thread of its own.
/// </summary>
/// <remarks>
/// <para>
/// Not with <c>Process.BeginOutputReadLine</c>. On Windows a program's output cannot be waited for
/// without keeping a thread, and that one keeps two of the pool for as long as the program runs. The pool
/// starts with one thread per processor and adds more slowly, so a few servers on a small machine left
/// every other job of the app waiting seconds for its turn. A blocked thread of our own costs no
/// processor time and is taken from nobody.
/// </para>
/// <para>
/// For a program that ends in a moment (an installer) the framework's way is fine, and waiting for it
/// also waits for the end of what it prints, which this does not.
/// </para>
/// </remarks>
internal static class ProgramOutput
{
    /// <summary>Starts reading, and lets go of <paramref name="output"/> when it ends.</summary>
    /// <param name="output">The program's output or error. Nobody else may read it.</param>
    /// <param name="threadName">What the thread is called in a debugger or a dump.</param>
    /// <param name="onLine">Called with each line, in order, on the reading thread.</param>
    public static void Read(StreamReader output, string threadName, Action<string> onLine) =>
        // In the background, so a program left open does not keep the app from closing.
        new Thread(() => ReadToEnd(output, onLine)) { IsBackground = true, Name = threadName }.Start();

    private static void ReadToEnd(StreamReader output, Action<string> onLine)
    {
        using (output)
        {
            // From the stream and not with ReadLine, which after a line ended in "\r" waits for the next
            // character before giving it.
            var decoder = output.CurrentEncoding.GetDecoder();
            var bytes = new byte[4096];
            var chars = new char[output.CurrentEncoding.GetMaxCharCount(bytes.Length)];
            var lines = new LineSplitter(onLine);
            while (ReadSome(output.BaseStream, bytes) is > 0 and var read)
                lines.Add(chars.AsSpan(0, decoder.GetChars(bytes, 0, read, chars, 0)));
            lines.End();
        }
    }

    /// <summary>What there is to read, waiting for it. 0 once the program has gone.</summary>
    private static int ReadSome(Stream stream, byte[] into)
    {
        try { return stream.Read(into, 0, into.Length); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            return 0;   // the pipe broke: the same as its end
        }
    }

    /// <summary>Cuts text that arrives in pieces into lines ended by "\n", "\r" or "\r\n".</summary>
    internal sealed class LineSplitter(Action<string> onLine)
    {
        private readonly StringBuilder _line = new();
        private bool _afterReturn;

        public void Add(ReadOnlySpan<char> text)
        {
            while (!text.IsEmpty)
            {
                // The "\n" of a "\r\n", which may come in the next piece: its line was already given.
                if (_afterReturn && text[0] == '\n') text = text[1..];
                _afterReturn = false;

                var end = text.IndexOfAny('\r', '\n');
                if (end < 0)
                {
                    _line.Append(text);
                    return;
                }
                _line.Append(text[..end]);
                _afterReturn = text[end] == '\r';
                text = text[(end + 1)..];
                Give();
            }
        }

        /// <summary>Nothing else is coming: what is left is a line, even with no line break.</summary>
        public void End()
        {
            if (_line.Length > 0) Give();
        }

        private void Give()
        {
            var line = _line.ToString();
            _line.Clear();
            onLine(line);
        }
    }
}

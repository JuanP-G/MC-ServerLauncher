using System.Text.RegularExpressions;

namespace McServerLauncher.Services;

/// <summary>
/// Asks a running Bedrock server how many players it has, and keeps the answer out of the console.
/// </summary>
/// <remarks>
/// <para>
/// Its joins and leaves are not read (<see cref="BedrockConsole"/>), but it answers <c>list</c>:
/// </para>
/// <code>
/// [16:35:51 INFO]: There are 0/10 players online:
///
/// </code>
/// <para>
/// <strong>Not knowing is not zero.</strong> Whoever asks here is about to stop the server because
/// nobody is on it, so a question with no answer, or with one that is not understood, leaves the count
/// unknown until the next one is.
/// </para>
/// </remarks>
internal sealed partial class BedrockPlayerCount
{
    /// <summary>What to type in the console to ask.</summary>
    internal const string Command = "list";

    /// <summary>How often a server is asked by itself.</summary>
    internal static readonly TimeSpan Every = TimeSpan.FromSeconds(20);

    /// <summary>How long an answer is waited for.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private DateTime? _askedAt;
    private DateTime? _lastAsked;
    private bool _namesAreNext;
    private TaskCompletionSource<int?>? _waiting;
    private int? _online;

    /// <summary>How many were on the last time it said, or null when it is not known.</summary>
    internal int? Online
    {
        get { lock (_gate) return _online; }
    }

    /// <summary>
    /// Whether it is time to ask again. Called on a clock, it is also what notices that the last
    /// question went unanswered.
    /// </summary>
    internal bool IsDue(DateTime now)
    {
        lock (_gate)
        {
            GiveUpIfLate(now);
            return _askedAt is null && (_lastAsked is null || now - _lastAsked >= Every);
        }
    }

    /// <summary>Notes that the question is being typed; the answer completes the task, null if none comes.</summary>
    internal Task<int?> Asked(DateTime now)
    {
        lock (_gate)
        {
            _askedAt = _lastAsked = now;
            _waiting ??= new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _waiting.Task;
        }
    }

    /// <summary>Lets go of a question that has waited too long, leaving the count unknown.</summary>
    internal void GiveUpIfLate(DateTime now)
    {
        lock (_gate)
        {
            if (_askedAt is not { } asked || now - asked < Patience) return;
            Finish(null);
        }
    }

    /// <summary>Forgets everything: the server stopped, or another run begins.</summary>
    internal void Reset()
    {
        lock (_gate)
        {
            Finish(null);
            _lastAsked = null;
            _namesAreNext = false;
        }
    }

    /// <summary>Takes a normalised line if it is the answer to a question of the app's own.</summary>
    /// <returns>Whether the line was the answer, and so is not for the console.</returns>
    internal bool Swallow(string line)
    {
        lock (_gate)
        {
            // The names come on a line of their own, with no prefix; it is there, empty, with nobody on.
            if (_namesAreNext)
            {
                _namesAreNext = false;
                if (ConsoleLineClassifier.MessageBody(line) is null) return true;
            }

            if (_askedAt is null || ConsoleLineClassifier.MessageBody(line) is not { } body) return false;
            var match = Answer().Match(body);
            if (!match.Success || !int.TryParse(match.Groups["online"].Value, out var online)) return false;

            _namesAreNext = true;
            Finish(online);
            return true;
        }
    }

    private void Finish(int? online)
    {
        _online = online;
        _askedAt = null;
        _waiting?.TrySetResult(online);
        _waiting = null;
    }

    [GeneratedRegex(@"^There are (?<online>\d+)/\d+ players online:\s*$")]
    private static partial Regex Answer();
}

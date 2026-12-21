using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using static McServerLauncher.Services.PlayitAgentIpc;

namespace McServerLauncher.Services;

/// <summary>The agent refused a request, with its reason.</summary>
public sealed class PlayitAgentException(AgentProblem problem) : Exception($"playitd: {problem.Code}: {problem.Message}")
{
    /// <summary>What the agent said.</summary>
    public AgentProblem Problem { get; } = problem;
}

/// <summary>
/// One conversation with <c>playitd --ipc stdio</c>: lines go to its stdin through
/// <paramref name="input"/>, and each line it writes on stdout is handed to <see cref="Receive"/>.
/// </summary>
/// <remarks>
/// <para>
/// The agent writes a hello first, unprompted; the channel answers it with a subscription, so the
/// agent sends every change of state from then on. Nothing is written before that hello, and nothing
/// at all to an agent that speaks another protocol version.
/// </para>
/// <para>
/// Every line is written whole under one lock: the agent stops reading at a line it cannot parse, and
/// in stdio mode losing its reader stops it.
/// </para>
/// <para>
/// <see cref="RequestAsync"/> is for what the app may want to ask later (its status, its state, the
/// link that claims a guest account); answers are matched to requests by id, so they may come back in
/// any order. Changing the agent's key over this channel is left out on purpose: the app hands the key
/// over in a file, and the agent's own reset deletes files.
/// </para>
/// </remarks>
public sealed class PlayitAgentChannel(TextWriter input)
{
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _waiting = new();
    private readonly List<string> _queued = [];
    private long _nextId;
    private bool _closed;

    /// <summary>True once the agent has said hello in the version this app speaks.</summary>
    public bool Greeted { get; private set; }

    /// <summary>Each line from the agent that is not the answer to a <see cref="RequestAsync"/>.</summary>
    public event Action<Message>? Received;

    /// <summary>The agent said hello in another protocol version, given here. It is not written to.</summary>
    public event Action<int>? WrongVersion;

    /// <summary>Takes one line the agent wrote on its stdout.</summary>
    public void Receive(string line)
    {
        var message = Read(line);
        switch (message)
        {
            case null:
                return;
            case Hello hello when hello.IpcVersion != PlayitAgentIpc.Version:
                WrongVersion?.Invoke(hello.IpcVersion);
                return;
            case Hello:
                Greet();
                break;
            case Response response when _waiting.TryRemove(response.RequestId, out var waiter):
                if (ProblemOf(response) is { } problem) waiter.TrySetException(new PlayitAgentException(problem));
                else waiter.TrySetResult(response.Data);
                return;
        }
        Received?.Invoke(message);
    }

    /// <summary>
    /// Asks the agent something, such as <c>get_status</c>, and returns the <c>data</c> of its answer.
    /// </summary>
    /// <param name="type">One of the request types in Playit's <c>ServiceRequest</c> that take no fields.</param>
    /// <exception cref="PlayitAgentException">The agent refused it.</exception>
    /// <exception cref="ObjectDisposedException">The conversation ended first.</exception>
    public Task<JsonElement> RequestAsync(string type)
    {
        var id = Interlocked.Increment(ref _nextId);
        var waiter = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = waiter;
        if (!Write(PlayitAgentIpc.Request(id, type)))
        {
            _waiting.TryRemove(id, out _);
            waiter.TrySetException(new ObjectDisposedException(nameof(PlayitAgentChannel)));
        }
        return waiter.Task;
    }

    /// <summary>
    /// Ends the conversation: closes the agent's stdin, which in stdio mode stops it, and fails every
    /// request still waiting.
    /// </summary>
    public void Close()
    {
        lock (_writeLock)
        {
            if (_closed) return;
            _closed = true;
            _queued.Clear();
            try { input.Dispose(); }
            catch (IOException) { /* the agent is already gone */ }
        }
        foreach (var id in _waiting.Keys)
            if (_waiting.TryRemove(id, out var waiter))
                waiter.TrySetException(new ObjectDisposedException(nameof(PlayitAgentChannel)));
    }

    private void Greet()
    {
        lock (_writeLock)
        {
            if (Greeted || _closed) return;
            Greeted = true;
            // Ids start at 1 for requests; the subscription takes 0 and its answer is passed on.
            WriteLine(PlayitAgentIpc.Request(0, "subscribe"));
            foreach (var line in _queued) WriteLine(line);
            _queued.Clear();
        }
    }

    /// <summary>Writes a request now, or keeps it for after the hello. False once closed.</summary>
    private bool Write(string line)
    {
        lock (_writeLock)
        {
            if (_closed) return false;
            if (!Greeted) _queued.Add(line);
            else WriteLine(line);
            return true;
        }
    }

    private void WriteLine(string line)
    {
        try
        {
            input.Write(line);
            input.Write('\n');
            input.Flush();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The agent exited; whoever runs it learns that from the process, not from here.
        }
    }
}

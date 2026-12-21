using System.Text.Json;
using McServerLauncher.Services;
using static McServerLauncher.Services.PlayitAgentIpc;

namespace McServerLauncher.Tests;

/// <summary>
/// The conversation with <c>playitd</c> over its stdin and stdout: what the app writes, and how an
/// answer finds the request it answers.
/// </summary>
public class PlayitAgentChannelTests
{
    private const string Hello3 = """{"message_kind":"hello","data":{"protocol":{"ipc_version":3,"capabilities":[]}}}""";

    private static string Answer(long id, string type, string data) =>
        """{"message_kind":"response","data":{"ipc_version":3,"request_id":""" + id
        + ""","response":{"type":""" + "\"" + type + "\"" + ""","data":""" + data + "}}}";

    private static string[] Lines(StringWriter w) =>
        w.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    private static long IdOf(string line)
    {
        using var doc = JsonDocument.Parse(line);
        return doc.RootElement.GetProperty("request_id").GetInt64();
    }

    [Fact]
    public void NothingIsWrittenBeforeTheAgentSaysHello()
    {
        var input = new StringWriter();
        _ = new PlayitAgentChannel(input);
        Assert.Empty(input.ToString());
    }

    [Fact]
    public void TheHelloIsAnsweredWithASubscription()
    {
        var input = new StringWriter();
        var channel = new PlayitAgentChannel(input);

        channel.Receive(Hello3);

        var line = Assert.Single(Lines(input));
        Assert.Contains("\"type\":\"subscribe\"", line);
        Assert.True(channel.Greeted);
    }

    [Fact]
    public void AnAgentThatSpeaksAnotherVersionIsNotWrittenTo()
    {
        var input = new StringWriter();
        var channel = new PlayitAgentChannel(input);
        int? refused = null;
        channel.WrongVersion += v => refused = v;

        channel.Receive("""{"message_kind":"hello","data":{"protocol":{"ipc_version":4,"capabilities":[]}}}""");

        Assert.Empty(input.ToString());
        Assert.Equal(4, refused);
        Assert.False(channel.Greeted);
    }

    [Fact]
    public async Task AnAnswerReachesTheRequestItAnswers()
    {
        var input = new StringWriter();
        var channel = new PlayitAgentChannel(input);
        channel.Receive(Hello3);

        var first = channel.RequestAsync("get_status");
        var second = channel.RequestAsync("get_state");
        var ids = Lines(input).Skip(1).Select(IdOf).ToArray();   // the first line is the subscription

        // Answered out of order, as nothing promises they come back in order.
        channel.Receive(Answer(ids[1], "state", """{"state":"starting"}"""));
        channel.Receive(Answer(ids[0], "status", """{"phase":"starting"}"""));

        Assert.Equal("starting", (await first).GetProperty("phase").GetString());
        Assert.Equal("starting", (await second).GetProperty("state").GetString());
    }

    [Fact]
    public async Task ARefusalIsThrownWithTheAgentsReason()
    {
        var input = new StringWriter();
        var channel = new PlayitAgentChannel(input);
        channel.Receive(Hello3);

        var request = channel.RequestAsync("get_account_login_url");
        var id = IdOf(Lines(input)[^1]);
        channel.Receive(Answer(id, "error", """{"code":"internal","message":"not a guest","retryable":false}"""));

        var ex = await Assert.ThrowsAsync<PlayitAgentException>(() => request);
        Assert.Equal("internal", ex.Problem.Code);
    }

    [Fact]
    public async Task ARequestBeforeTheHelloWaitsForIt()
    {
        // The agent drops a connection over a line it cannot read, and in stdio mode that stops it.
        var input = new StringWriter();
        var channel = new PlayitAgentChannel(input);

        var request = channel.RequestAsync("get_status");
        Assert.Empty(input.ToString());

        channel.Receive(Hello3);
        var lines = Lines(input);
        Assert.Equal(2, lines.Length);
        Assert.Contains("subscribe", lines[0]);
        channel.Receive(Answer(IdOf(lines[1]), "status", "{}"));
        await request;
    }

    [Fact]
    public async Task ClosingFailsWhatWasStillWaiting()
    {
        var channel = new PlayitAgentChannel(new StringWriter());
        channel.Receive(Hello3);
        var request = channel.RequestAsync("get_status");

        channel.Close();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => request);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => channel.RequestAsync("get_status"));
    }

    [Fact]
    public async Task ManyRequestsAtOnceNeverShareALine()
    {
        var input = new StringWriter();
        var channel = new PlayitAgentChannel(input);
        channel.Receive(Hello3);

        // Only the writing is awaited: nobody answers these.
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() => { _ = channel.RequestAsync("get_status"); })));

        var lines = Lines(input);
        Assert.Equal(201, lines.Length);
        Assert.All(lines, l => JsonDocument.Parse(l).Dispose());   // each one whole
        Assert.Equal(lines.Length, lines.Select(IdOf).Distinct().Count());
    }

    [Fact]
    public void WhatIsNotAnAnswerToARequestIsPassedOn()
    {
        var channel = new PlayitAgentChannel(new StringWriter());
        var seen = new List<Message>();
        channel.Received += seen.Add;
        channel.Receive(Hello3);

        channel.Receive("""{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"lifecycle","data":{"state":"starting"}}}}""");
        channel.Receive(Answer(1, "subscribe", """{"snapshot":{"lifecycle":{"state":"starting"}}}"""));
        channel.Receive("garbage");

        Assert.Collection(seen,
            m => Assert.IsType<Hello>(m),
            m => Assert.IsType<LifecycleEvent>(m),
            m => Assert.Equal("subscribe", Assert.IsType<Response>(m).Type));
    }
}

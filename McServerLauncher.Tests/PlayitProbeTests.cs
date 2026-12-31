using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Playit's own visitor is told apart from the people on a server (issue #352).</summary>
/// <remarks>
/// What each part does with it is tested where the part is: the notices in <see cref="ShellTests"/> and
/// <see cref="JoinNoticeTests"/>, the waking in <see cref="IdleAsksTheServerTests"/>.
/// </remarks>
public class PlayitProbeTests
{
    [Theory]
    [InlineData("PlayitProbe", true)]
    [InlineData("playitprobe", true)]
    [InlineData("PlayitProbe2", false)]
    [InlineData(".PlayitProbe", false)]   // a Bedrock player with that name is a person
    [InlineData("Alice", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyItsExactNameIsIt(string? player, bool probe) => Assert.Equal(probe, PlayitProbe.Is(player));

    [Fact]
    public void ItIsNotOneOfThePeopleOn()
    {
        Assert.Equal(0, PlayitProbe.PeopleIn(["PlayitProbe"]));
        Assert.Equal(1, PlayitProbe.PeopleIn(["PlayitProbe", "Alice"]));
    }

    /// <summary>
    /// The server counts it too, so its answer has it taken off — but only when the console showed it: a
    /// player the console missed must still keep the server up, and no answer stays no answer.
    /// </summary>
    [Theory]
    [InlineData(1, true, 0)]
    [InlineData(2, true, 1)]
    [InlineData(0, true, 0)]      // it left while the question was in the air
    [InlineData(null, true, null)]
    [InlineData(1, false, 1)]
    public void ItIsTakenOffWhatTheServerSays(int? online, bool probeIsOn, int? people) =>
        Assert.Equal(people, PlayitProbe.PeopleIn(online, probeIsOn ? ["PlayitProbe"] : []));
}

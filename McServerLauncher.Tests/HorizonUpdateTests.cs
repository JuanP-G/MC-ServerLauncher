using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Moving a Horizon server to another build and back, with a program that stands in for Horizon.</summary>
public sealed class HorizonUpdateTests : IDisposable
{
    private const string Old = "nightly-2026-11-28-aaaaaaa";
    private const string Current = "nightly-2026-12-06-bbbbbbb";
    private const string Next = "nightly-2026-12-12-ccccccc";

    private readonly string _root = Directory.CreateTempSubdirectory("hz-update").FullName;
    private readonly List<string> _ran = [];
    private readonly HashSet<string> _installed = [Old, Current, Next];

    /// <summary>The <c>config</c> call of this build fails, as one that cannot read the file would.</summary>
    private string? _refuses;

    private bool _writes = true;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Folder => Path.Combine(_root, "server");

    private string Toml => HorizonConfig.PathIn(Folder);

    private string Resources(string tag) => Path.Combine(_root, "resources", tag);

    private HorizonUpdate Update() => new(
        tag => _installed.Contains(tag) ? tag : null,
        Resources,
        (program, args) =>
        {
            _ran.Add(program + " " + string.Join(' ', args.Skip(2)));
            if (_writes && args.Contains("set")) File.WriteAllText(Toml, "resources of " + program);
            return program == _refuses && !args.Contains("set") ? (1, "cannot read it") : (0, "");
        });

    private ServerConfig Server(string previous = "")
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Toml, "as it was");
        foreach (var tag in _installed) Directory.CreateDirectory(Resources(tag));
        return new ServerConfig
        {
            Name = "hz",
            FolderPath = Folder,
            Type = ServerType.Horizon,
            ModLoaderVersion = Current,
            PreviousModLoaderVersion = previous,
        };
    }

    [Theory]
    [InlineData(Next, Current, true)]
    [InlineData("nightly-2026-12-06-ddddddd", Current, true)]   // rebuilt the same day
    [InlineData(Current, Current, false)]
    [InlineData(Old, Current, false)]
    public void ANewerBuildIsAnotherOneDatedNoEarlier(string offered, string current, bool newer) =>
        Assert.Equal(newer, HorizonUpdate.IsNewer(offered, current));

    [Fact]
    public void TheTwoMovesCopyTheWorldUnderDifferentNamesBothKeptAsTheUsers()
    {
        Assert.NotEqual(HorizonUpdate.BeforeUpdate, HorizonUpdate.BeforeGoingBack);
        Assert.True(WorldBackupService.IsTheUsers(HorizonUpdate.BeforeUpdate));
        Assert.True(WorldBackupService.IsTheUsers(HorizonUpdate.BeforeGoingBack));
    }

    [Fact]
    public void ABuildIsShownByItsDate() =>
        Assert.Equal("2026-12-06 (bbbbbbb)", HorizonUpdate.Display(Current));

    [Fact]
    public void SwitchingMovesTheProgramAndTheGameFilesAndKeepsTheOneLeft()
    {
        var config = Server(previous: Old);

        var dropped = Update().Switch(config, Next);

        Assert.Equal(Next, config.ModLoaderVersion);
        Assert.Equal(Current, config.PreviousModLoaderVersion);
        Assert.Equal(Old, dropped);
        // Both run by the new program: the one that has to live with the file from now on.
        Assert.Equal(
            [$"{Next} config set engine.resources={Resources(Next).Replace('\\', '/')}", $"{Next} config"],
            _ran);
    }

    [Fact]
    public void GoingBackSwapsTheTwoAndDropsNothing()
    {
        var config = Server(previous: Old);
        var update = Update();
        Assert.True(update.CanGoBack(config));

        Assert.Null(update.Switch(config, Old));

        Assert.Equal(Old, config.ModLoaderVersion);
        Assert.Equal(Current, config.PreviousModLoaderVersion);
    }

    [Fact]
    public void ABuildThatCannotReadTheSettingsChangesNothing()
    {
        var config = Server();
        _refuses = Next;

        var ex = Assert.Throws<UserFacingException>(() => Update().Switch(config, Next));

        Assert.Contains("cannot read it", ex.Message);
        Assert.Equal(Current, config.ModLoaderVersion);
        Assert.Equal("", config.PreviousModLoaderVersion);
        Assert.Equal("as it was", File.ReadAllText(Toml));
    }

    [Fact]
    public void ABuildWithoutItsGameFilesIsNotSwitchedTo()
    {
        var config = Server(previous: Old);
        Directory.Delete(Resources(Old));
        var update = Update();

        Assert.False(update.CanGoBack(config));
        Assert.Throws<UserFacingException>(() => update.Switch(config, Old));
        Assert.Empty(_ran);
        Assert.Equal(Current, config.ModLoaderVersion);
    }

    [Fact]
    public void ABuildIsDeletedOnlyWhenNoServerUsesItOrCanGoBackToIt()
    {
        var versions = Path.Combine(_root, "versions");
        var resources = Path.Combine(_root, "resources");
        var kept = Path.Combine(versions, Current);
        var gone = Path.Combine(versions, Old);
        Directory.CreateDirectory(kept);
        Directory.CreateDirectory(gone);
        Directory.CreateDirectory(Resources(Old));
        ServerConfig[] servers = [new() { Type = ServerType.Horizon, ModLoaderVersion = Next, PreviousModLoaderVersion = Current }];

        HorizonUpdate.Prune(Current, servers, versions, resources);
        HorizonUpdate.Prune(Old, servers, versions, resources);

        Assert.True(Directory.Exists(kept));
        Assert.False(Directory.Exists(gone));
        Assert.False(Directory.Exists(Resources(Old)));
    }
}

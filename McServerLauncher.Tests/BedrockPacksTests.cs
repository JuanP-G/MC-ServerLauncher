using System.IO.Compression;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>Bringing packs to a Bedrock server and choosing which its world uses.</summary>
public sealed class BedrockPacksTests : IDisposable
{
    private const string World = "Casa";
    private const string BagsB = "11111111-1111-4111-8111-111111111111";
    private const string BagsR = "22222222-2222-4222-8222-222222222222";
    private const string Other = "33333333-3333-4333-8333-333333333333";

    private readonly string _root = Directory.CreateTempSubdirectory("mcsl-packs-").FullName;
    private readonly string _server;

    public BedrockPacksTests()
    {
        _server = Path.Combine(_root, "server");
        Directory.CreateDirectory(Path.Combine(_server, "worlds", World));
        File.WriteAllText(Path.Combine(_server, "worlds", World, "level.dat"), "x");
        File.WriteAllText(Path.Combine(_server, "server.properties"), "level-name=Casa\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temporary folder */ }
    }

    private static string Manifest(string id, string name, string type = "data", string version = "[1, 2, 0]",
        string? needs = null) => $$"""
        // written by hand, as many are
        { "format_version": 2,
          "header": { "name": "{{name}}", "uuid": "{{id}}", "version": {{version}}, },
          "modules": [ { "type": "{{type}}", "uuid": "{{Guid.NewGuid()}}", "version": [1,0,0] } ],
          "dependencies": [ { "module_name": "@minecraft/server", "version": "1.8.0" }
            {{(needs is null ? "" : $", {{ \"uuid\": \"{needs}\", \"version\": [1,2,0] }}")}} ]
        }
        """;

    private string Zip(string name, params (string Path, object Content)[] files)
    {
        var path = Path.Combine(_root, name);
        File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (inside, content) in files)
        {
            using var stream = zip.CreateEntry(inside).Open();
            // With the mark some editors leave at the start of a file.
            var bytes = content as byte[] ?? [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes((string)content)];
            stream.Write(bytes);
        }
        return path;
    }

    private string Addon() => Zip("bags.mcaddon",
        ("Bags BP/manifest.json", Manifest(BagsB, "Bags", needs: BagsR)),
        ("Bags RP/manifest.json", Manifest(BagsR, "Bags", "resources")),
        ("Bags RP/textures/a.png", "x"));

    private IReadOnlyList<BedrockPack> List(BedrockPackKind kind) => BedrockPacks.List(_server, World, kind);

    private string ActiveJson(string kind) =>
        File.ReadAllText(Path.Combine(_server, "worlds", World, $"world_{kind}_packs.json"));

    [Fact]
    public void AnAddonBringsItsTwoPacksAndTurningOneOnBringsTheOther()
    {
        var brought = BedrockPacks.Import(_server, Addon(), serverIsStopped: false);
        Assert.Equal(2, brought.Count);
        Assert.Equal("1.2.0", brought[0].Version);
        Assert.False(Directory.Exists(Path.Combine(_server, ".bedrock-import")));

        var behavior = Assert.Single(List(BedrockPackKind.Behavior));
        Assert.False(behavior.Active);
        BedrockPacks.SetActive(_server, World, behavior, active: true);

        Assert.True(Assert.Single(List(BedrockPackKind.Behavior)).Active);
        var resource = Assert.Single(List(BedrockPackKind.Resource));
        Assert.True(resource.Active);
        using var json = System.Text.Json.JsonDocument.Parse(ActiveJson("behavior"));
        Assert.Equal(BagsB, json.RootElement[0].GetProperty("pack_id").GetString());
        Assert.Equal(2, json.RootElement[0].GetProperty("version")[1].GetInt32());

        // The behaviour pack still needs it.
        Assert.Throws<UserFacingException>(() => BedrockPacks.SetActive(_server, World, resource, active: false));
    }

    [Fact]
    public void PacksInsideAnAddonAsFilesAreFoundToo()
    {
        var inner = File.ReadAllBytes(Zip("inner.mcpack", ("manifest.json", Manifest(Other, "Inner"))));
        var file = Zip("nested.mcaddon", ("inner.mcpack", inner), ("readme.txt", "hello"));
        Assert.Equal("Inner", Assert.Single(BedrockPacks.Import(_server, file, serverIsStopped: true)).Name);
    }

    [Fact]
    public void APackThatNeedsOneThatIsNotHereStaysOff()
    {
        BedrockPacks.Import(_server, Zip("half.mcpack", ("manifest.json", Manifest(BagsB, "Bags", needs: BagsR))), true);
        var pack = Assert.Single(List(BedrockPackKind.Behavior));
        Assert.True(BedrockPacks.IsMissingSomething(pack, BedrockPacks.Ids(_server, World)));
        Assert.Throws<UserFacingException>(() => BedrockPacks.SetActive(_server, World, pack, active: true));
    }

    [Fact]
    public void ANewVersionReplacesTheOldOneAndTheWorldAsksForIt()
    {
        var one = Zip("a.mcpack", ("manifest.json", Manifest(Other, "Mine")), ("old.txt", "x"));
        BedrockPacks.Import(_server, one, true);
        BedrockPacks.SetActive(_server, World, List(BedrockPackKind.Behavior)[0], active: true);

        var two = Zip("b.mcpack", ("manifest.json", Manifest(Other, "Mine", version: "\"2.0.0-beta\"")));
        Assert.Throws<UserFacingException>(() => BedrockPacks.Import(_server, two, serverIsStopped: false));
        var brought = Assert.Single(BedrockPacks.Import(_server, two, serverIsStopped: true));
        BedrockPacks.SetActive(_server, World, brought, active: true);

        var pack = Assert.Single(List(BedrockPackKind.Behavior));
        Assert.Equal("2.0.0-beta", pack.Version);
        Assert.False(File.Exists(Path.Combine(pack.Folder, "old.txt")));
        Assert.Contains("\"2.0.0-beta\"", ActiveJson("behavior"));
    }

    [Fact]
    public void TheOrderIsTheOneChosenAndPacksThatAreNotHereDoNotGetInTheWay()
    {
        foreach (var (id, name) in new[] { (BagsB, "One"), (Other, "Two") })
            BedrockPacks.Import(_server, Zip(name + ".mcpack", ("manifest.json", Manifest(id, name))), true);
        File.WriteAllText(Path.Combine(_server, "worlds", World, "world_behavior_packs.json"),
            $$"""[{"pack_id":"{{BagsB}}","version":[1,2,0]},{"pack_id":"{{BagsR}}","version":[1,0,0]},{"pack_id":"{{Other}}","version":[1,2,0]}]""");
        Assert.Equal(["One", "Two"], List(BedrockPackKind.Behavior).Select(p => p.Name));

        BedrockPacks.Move(_server, World, List(BedrockPackKind.Behavior)[1], -1);

        Assert.Equal(["Two", "One"], List(BedrockPackKind.Behavior).Select(p => p.Name));
        Assert.Contains(BagsR, ActiveJson("behavior"));   // not ours to forget
    }

    [Fact]
    public void TheBuildsOwnPacksAreNotListedAndAnOwnersNeverPassesForOne()
    {
        var shipped = Path.Combine(_server, "behavior_packs", "vanilla_1.21");
        Directory.CreateDirectory(shipped);
        File.WriteAllText(Path.Combine(shipped, "manifest.json"), Manifest(BagsB, "vanilla"));
        BedrockPacks.Import(_server, Zip("v.mcpack", ("manifest.json", Manifest(Other, "vanilla"))), true);

        Assert.Equal(Other, Assert.Single(List(BedrockPackKind.Behavior)).Id);
    }

    [Fact]
    public void WhatAnEarlierBuildBroughtIsStillNotTheOwners()
    {
        void Has(string root, string name, string id)
        {
            var folder = Path.Combine(root, "behavior_packs", name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "manifest.json"), Manifest(id, name));
        }

        var build = Path.Combine(_root, "build");
        Has(_server, "vanilla_1.26.60", BagsB);   // an adopted folder: no list of the build's own yet
        Has(_server, "Mine", Other);
        Has(build, "odd_name", BagsR);
        BedrockPacks.RememberShipped(build, _server);
        Has(_server, "odd_name", BagsR);
        Assert.Equal(Other, Assert.Single(List(BedrockPackKind.Behavior)).Id);

        // The next build no longer brings it, and it stays in the folder.
        Directory.Delete(Path.Combine(build, "behavior_packs", "odd_name"), recursive: true);
        BedrockPacks.RememberShipped(build, _server);
        Assert.Equal(Other, Assert.Single(List(BedrockPackKind.Behavior)).Id);
    }

    [Theory]
    [InlineData("skin_pack")]
    [InlineData("world_template")]
    public void AFileWithNothingForAServerIsRefused(string type)
    {
        Assert.Throws<UserFacingException>(() =>
            BedrockPacks.Import(_server, Zip("x.mcpack", ("manifest.json", Manifest(Other, "X", type))), true));
        var text = Path.Combine(_root, "text.mcpack");
        File.WriteAllText(text, "not a zip");
        Assert.Throws<UserFacingException>(() => BedrockPacks.Import(_server, text, true));
    }

    [Fact]
    public async Task TheTabBringsPacksTurnsThemOnAndSaysWhenARestartIsNeeded()
    {
        var running = true;
        var config = new ServerConfig { FolderPath = _server, Type = ServerType.Bedrock };
        var tab = new BedrockPacksViewModel(config, () => running, () => World);
        await tab.ImportAsync([Addon()]);

        Assert.Null(tab.Problem);
        Assert.True(Assert.Single(tab.Behavior).Active);
        Assert.True(Assert.Single(tab.Resource).Active);
        Assert.True(tab.NeedsRestart);
        Assert.False(tab.Behavior[0].CanDelete);   // the running server has it open

        tab.ServerChanged(started: true);
        Assert.False(tab.NeedsRestart);

        tab.Resource[0].Active = false;            // needed by the other: refused, and the switch goes back
        Assert.NotNull(tab.Problem);
        Assert.True(tab.Resource[0].Active);

        running = false;
        tab.ForceResource = true;
        Assert.Contains("texturepack-required=true", File.ReadAllText(config.PropertiesPath));
    }

    [Fact]
    public async Task BeforeTheWorldExistsPacksWait()
    {
        var config = new ServerConfig { FolderPath = _server, Type = ServerType.Bedrock };
        var tab = new BedrockPacksViewModel(config, () => false, () => "Nuevo");
        await tab.ImportAsync([Addon()]);
        Assert.Null(tab.Problem);
        Assert.False(tab.HasWorld);
        Assert.False(tab.Behavior[0].CanToggle);
        Assert.False(Directory.Exists(Path.Combine(_server, "worlds", "Nuevo")));
    }

    [Fact]
    public async Task ABedrockFolderIsTakenOverAsItIs()
    {
        File.WriteAllText(Path.Combine(_server, BedrockServer.ExecutableName), "x");
        File.WriteAllText(Path.Combine(_server, "server.properties"), "level-name=Casa\nserver-port=19140\nallow-list=true\n");
        File.WriteAllText(Path.Combine(_server, "allowlist.json"), "[{\"name\":\"Ana\"}]");
        var before = Directory.GetFiles(_server).ToDictionary(f => f, File.ReadAllText);

        var found = new ServerDetectionService().Detect(_server);
        Assert.Equal(ServerType.Bedrock, found.Type);
        Assert.Equal(19140, found.Port);
        Assert.True(found.HasWorld);

        var form = new ExistingServerForm("Casa", _server, ServerType.Bedrock, "1.21.1", null, 2, 4, "java",
            Playit: true, false, false, false);
        Assert.Null(ExistingServer.Problem(form, found, []));
        var config = await new ServerProvisioningService().AdoptAsync(form, found, 19140, null, false, _ => { });

        Assert.Equal(ServerType.Bedrock, config.Type);
        Assert.False(config.PlayitEnabled);               // or a tunnel that carries nothing would be made
        Assert.Equal(string.Empty, config.GameVersion);   // Java's list has nothing to say about it
        Assert.Equal(BedrockServer.ExecutableName, config.JarFile);
        Assert.Equal(before, Directory.GetFiles(_server).ToDictionary(f => f, File.ReadAllText));

        File.Delete(Path.Combine(_server, BedrockServer.ExecutableName));
        Assert.Equal("Bedrock_ExistingNoProgram", ExistingServer.Problem(form, found, []));
    }
}

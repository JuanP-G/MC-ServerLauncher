using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>
/// What the new-server panel says when Create or Add is pressed on a form it will not act on, and in
/// which order it checks. The questions are all answered "no", so nothing is ever created.
/// </summary>
[Collection("avalonia")]
public sealed class NewServerNoticeTests : IDisposable
{
    private readonly AvaloniaFixture _ui;
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-notice").FullName;

    public NewServerNoticeTests(AvaloniaFixture ui) => _ui = ui;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort */ }
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().First(c => c.Name == name);

    /// <summary>Presses a button and returns what each dialog it opened said, closing them as "no".</summary>
    private static List<string> Press(NewServerView view, string button)
    {
        var said = new List<string>();
        using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            said.Add(window.GetLogicalDescendants().OfType<TextBlock>().First().Text!);
            window.Close();
        });
        Named<Button>(view, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return said;
    }

    private static NewServerView Creating(string name, string parent, int[]? used = null)
    {
        var view = new NewServerView(used);
        view.ChooseCreate();
        // A native type has no Minecraft version to pick, so nothing here waits for the version list.
        Named<ServerTypePicker>(view, "TypePicker").SelectedType = ServerType.Pumpkin;
        Named<TextBox>(view, "NameBox").Text = name;
        Named<TextBox>(view, "ParentFolderBox").Text = parent;
        Named<CheckBox>(view, "EulaCheck").IsChecked = true;
        return view;
    }

    private void Creating(Action<NewServerView> set, string expected, string name = "Survival", int[]? used = null) =>
        _ui.Run(() =>
        {
            var view = Creating(name, _folder, used);
            set(view);
            var done = false;
            view.Completed += _ => done = true;

            Assert.Equal([expected], Press(view, "CreateButton"));
            Assert.False(done);
        });

    private static int FreePort() => new PortService().FindFreePort(25700, new HashSet<int>())!.Value;

    [Fact]
    public void ANameIsAskedForBeforeAnythingElse() =>
        Creating(v => Named<TextBox>(v, "ParentFolderBox").Text = Path.Combine(_folder, "no"),
            Localizer.Get("Msg_NameRequired"), name: "  ");

    [Fact]
    public void ThenTheFolderToCreateIn() =>
        Creating(v => Named<TextBox>(v, "ParentFolderBox").Text = Path.Combine(_folder, "no"),
            Localizer.Get("Msg_FolderNotExistCreate"));

    [Fact]
    public void APortAnotherServerHolds() =>
        Creating(v => Named<NumericUpDown>(v, "PortBox").Value = 25601,
            Localizer.Format("Msg_PortAssigned", 25601), used: [25601]);

    [Fact]
    public void APortSomethingElseIsListeningOn()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Creating(v => Named<NumericUpDown>(v, "PortBox").Value = port,
                Localizer.Format("Msg_PortInUseOther", port));
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public void ANameThatCannotBeAFolder() =>
        _ui.Run(() =>
        {
            var view = Creating("a:b", _folder);
            Named<NumericUpDown>(view, "PortBox").Value = FreePort();
            var issue = ServerNameRule.Check(Path.Combine(_folder, "a:b"), ServerType.Pumpkin);
            if (issue is null) return;   // a colon is an ordinary character outside Windows

            var said = Assert.Single(Press(view, "CreateButton"));
            Assert.Contains(ServerNameRule.Clean("a:b"), said);
        });

    [Fact]
    public void AFolderWithFilesInItIsAskedAboutLast()
    {
        var target = Directory.CreateDirectory(Path.Combine(_folder, "Survival")).FullName;
        File.WriteAllText(Path.Combine(target, "keep.txt"), "mine");

        Creating(v => Named<NumericUpDown>(v, "PortBox").Value = FreePort(),
            Localizer.Format("Msg_FolderExists", target));

        Assert.Equal(["keep.txt"], Directory.GetFiles(target).Select(Path.GetFileName));
    }

    private static ServerDetection AServer() => new()
    {
        Type = ServerType.Paper, GameVersion = "1.21.1", JarFile = "server.jar", Port = 25565,
        Jars = ["server.jar"],
    };

    private NewServerView Adopting(string folder, ServerDetection found, int[]? used = null, string[]? registered = null)
    {
        var view = new NewServerView(used, registered);
        view.ChooseAdd();
        view.ShowDetection(folder, found);
        Named<CheckBox>(view, "EulaCheck").IsChecked = true;
        return view;
    }

    [Fact]
    public void AFolderTheAppAlreadyManagesIsRefused() =>
        _ui.Run(() =>
        {
            var view = Adopting(_folder, AServer(), registered: [_folder]);

            var problem = ExistingServer.Problem(
                new ExistingServerForm("x", _folder, ServerType.Paper, "1.21.1", null, 2, 4, "java",
                    false, false, false, false, MemoryMode.Automatic), AServer(), [_folder])!;
            Assert.Equal([Localizer.Get(problem)], Press(view, "AddButton"));
        });

    [Fact]
    public void AnAdoptedServerCannotTakeAnothersPort() =>
        _ui.Run(() =>
        {
            File.WriteAllText(Path.Combine(_folder, "server.jar"), "jar");
            var view = Adopting(_folder, AServer(), used: [25565]);

            Assert.Equal([Localizer.Format("Msg_PortAssigned", 25565)], Press(view, "AddButton"));
        });

    [Fact]
    public void AnAdoptedFolderWithAnAwkwardNameIsAskedAbout()
    {
        // Bukkit software refuses '!' anywhere in the path: a warning here, not a refusal.
        var awkward = Directory.CreateDirectory(Path.Combine(_folder, "Hola!")).FullName;
        File.WriteAllText(Path.Combine(awkward, "server.jar"), "jar");

        _ui.Run(() =>
        {
            var view = Adopting(awkward, AServer());
            var done = false;
            view.Completed += _ => done = true;

            var said = Assert.Single(Press(view, "AddButton"));
            Assert.EndsWith(Localizer.Get("Cs_ExistingAddAnyway"), said);
            Assert.False(done);
        });
    }
}

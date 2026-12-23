using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>
/// What the new-server panel says when Create or Add is pressed on a form it will not act on, and in
/// which order it checks; and how a question in its strip is answered. None of it opens a window.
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

    /// <summary>
    /// No versions from Mojang: with none, answering "yes" has no Java to prepare and stays on this
    /// computer.
    /// </summary>
    private static NewServerView Offline(NewServerView view)
    {
        view.VersionList = () => Task.FromResult((string.Empty, new List<MinecraftVersion>()));
        return view;
    }

    private static void Click(NewServerView view, string button)
    {
        Named<Button>(view, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Presses a button, returns what the strip then says and answers any question "no".</summary>
    private static List<string> Press(NewServerView view, string button)
    {
        var windows = new List<Window>();
        using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            windows.Add(window);
            window.Close();   // a message box left open would block the rest of the run
        });
        Click(view, button);

        Assert.Empty(windows);
        List<string> said = view.Notice.IsShown ? [view.Notice.Text] : [];
        if (view.Notice.IsQuestion) view.Notice.Dismiss();
        Dispatcher.UIThread.RunJobs();
        return said;
    }

    private static NewServerView Creating(string name, string parent, int[]? used = null)
    {
        var view = Offline(new NewServerView(used));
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
        Type = ServerType.Paper,
        GameVersion = "1.21.1",
        JarFile = "server.jar",
        Port = 25565,
        Jars = ["server.jar"],
    };

    private NewServerView Adopting(string folder, ServerDetection found, int[]? used = null, string[]? registered = null)
    {
        var view = Offline(new NewServerView(used, registered));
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

    /// <summary>A server's folder with a '!' in its name, which Bukkit software refuses.</summary>
    private string AwkwardFolder()
    {
        var awkward = Directory.CreateDirectory(Path.Combine(_folder, "Hola!")).FullName;
        File.WriteAllText(Path.Combine(awkward, "server.jar"), "jar");
        return awkward;
    }

    [Fact]
    public void AnAdoptedFolderWithAnAwkwardNameIsAskedAbout()
    {
        // A warning here, not a refusal.
        var awkward = AwkwardFolder();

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

    /// <summary>A panel that has just asked about <see cref="AwkwardFolder"/>.</summary>
    private NewServerView Asked(Action<NewServerView>? before = null)
    {
        var view = Adopting(AwkwardFolder(), AServer());
        before?.Invoke(view);
        Click(view, "AddButton");
        Assert.True(view.Notice.IsQuestion);
        return view;
    }

    [Fact]
    public void YesTakesTheFolderOver() =>
        _ui.Run(() =>
        {
            NewServerResult? made = null;
            var view = Asked(v => v.Completed += result => made = result);
            Assert.Equal(Localizer.Get("New_AddAnyway"), view.Notice.YesText);
            Assert.Equal(Localizer.Get("New_ChooseOtherFolder"), view.Notice.NoText);

            view.Notice.YesCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(made);
            Assert.Equal("java", made.Config.JavaPath);
            Assert.False(view.Notice.IsShown);
        });

    [Fact]
    public void AQuestionShutsTheFormUntilItIsAnswered() =>
        _ui.Run(() =>
        {
            var view = Asked();
            var form = Named<Grid>(view, "FormPanel");
            var add = Named<Button>(view, "AddButton");
            var question = view.Notice.Text;

            Assert.False(form.IsEnabled);
            Assert.False(add.IsEnabled);
            Assert.True(Named<Button>(view, "CancelButton").IsEnabled);

            Click(view, "AddButton");   // a second press, as from the keyboard, asks nothing new
            Assert.Equal(question, view.Notice.Text);

            view.Notice.DismissCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(form.IsEnabled);
            Assert.True(add.IsEnabled);
        });

    [Theory]
    [InlineData("CancelButton")]
    [InlineData("BackButton")]
    public void CancelAndBackAnswerTheQuestionFirstAndGoNoFurther(string button) =>
        _ui.Run(() =>
        {
            var left = false;
            var view = Asked(v => v.Cancelled += () => left = true);
            var details = Named<Grid>(view, "FormPanel");

            Click(view, button);

            Assert.False(view.Notice.IsShown);
            Assert.False(left);
            Assert.True(details.IsEnabled);
            Assert.True(Named<Button>(view, "AddButton").IsVisible);   // still on the details
        });

    [Fact]
    public void ThePanelGoingAwayAnswersNo() =>
        _ui.Run(() =>
        {
            var view = Adopting(AwkwardFolder(), AServer());
            var done = false;
            view.Completed += _ => done = true;
            AvaloniaFixture.WithoutIcons(view);
            var window = new Window { Content = view };
            window.Show();
            Click(view, "AddButton");
            Assert.True(view.Notice.IsQuestion);

            window.Content = null;
            Dispatcher.UIThread.RunJobs();

            Assert.False(view.Notice.IsShown);
            Assert.False(done);
            window.Close();
        });

    [Fact]
    public void WhatWasSaidGoesWithTheStepItWasSaidOn() =>
        _ui.Run(() =>
        {
            var view = Creating("  ", _folder);
            Click(view, "CreateButton");
            Assert.True(view.Notice.IsShown);

            view.ChooseAdd();

            Assert.False(view.Notice.IsShown);
        });

    [Fact]
    public void AQuestionTakesTheKeyboardOnNoAndEscAnswersIt() =>
        _ui.Run(() =>
        {
            var view = Adopting(AwkwardFolder(), AServer());
            var done = false;
            view.Completed += _ => done = true;
            AvaloniaFixture.WithoutIcons(view);
            var window = new Window { Content = view };
            window.Show();
            Click(view, "AddButton");

            var no = Named<Button>(view, "NoButton");
            Assert.True(no.IsFocused);

            no.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Dispatcher.UIThread.RunJobs();

            Assert.False(view.Notice.IsShown);
            Assert.False(done);
            window.Close();
        });

    /// <summary>A folder whose new port cannot be written: a folder sits where the file would go.</summary>
    private NewServerView Failing(out List<string> offScreen)
    {
        File.WriteAllText(Path.Combine(_folder, "server.jar"), "jar");
        Directory.CreateDirectory(Path.Combine(_folder, "server.properties"));
        var view = Adopting(_folder, AServer());
        Named<NumericUpDown>(view, "PortBox").Value = FreePort();
        var told = offScreen = [];
        view.TellOffScreen = told.Add;
        return view;
    }

    [Fact]
    public void AFailureLeavesTheFormUsableAndSaysWhatHappened() =>
        _ui.Run(() =>
        {
            var view = Failing(out var offScreen);

            Click(view, "AddButton");

            Assert.True(view.Notice.IsShown);
            Assert.False(view.Notice.IsQuestion);
            Assert.True(Named<Grid>(view, "FormPanel").IsEnabled);
            Assert.True(Named<Button>(view, "AddButton").IsEnabled);
            Assert.Empty(offScreen);
        });

    [Fact]
    public void AFailureWhileThePanelIsPutAwayIsAlsoSaidOutsideIt() =>
        _ui.Run(() =>
        {
            var view = Failing(out var offScreen);
            AvaloniaFixture.WithoutIcons(view);
            var host = new Panel { Children = { view }, IsVisible = false };
            var window = new Window { Content = host };
            window.Show();

            Click(view, "AddButton");

            Assert.Equal(view.Notice.Text, Assert.Single(offScreen));
            window.Close();
        });
}

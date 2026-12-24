using Avalonia.Controls;
using Avalonia.Threading;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>
/// The low findings of the 2026-11-09 audit in shutdown, console, new server and failed updates
/// (#160) that need the app's view models: each test fails on the code before its fix.
/// </summary>
[Collection("avalonia")]
public class Audit160LowsTests : IDisposable
{
    private sealed class RecordingDialogs : IDialogService
    {
        public Task<PlayitAnswer?> AskPlayitAccountAsync() => Task.FromResult<PlayitAnswer?>(null);

        public Task<string?> PickZipDestinationAsync(string title, string suggestedName) =>
            Task.FromResult<string?>(null);

        public Task<MissingDependenciesChoice> AskMissingDependenciesAsync(string serverName,
            IReadOnlyList<ContentDependencyCheck.Missing> missing) =>
            Task.FromResult(MissingDependenciesChoice.Cancel);

        public List<string> Shown { get; } = [];

        public Task ShowAsync(string message, string title)
        {
            Shown.Add(message);
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string message, string title)
        {
            Shown.Add(message);
            return Task.FromResult(false);
        }
    }

    private readonly string _dataDir = Directory.CreateTempSubdirectory("mcl-160-").FullName;

    public Audit160LowsTests(AvaloniaFixture ui) => _ = ui;

    public void Dispose()
    {
        try { Directory.Delete(_dataDir, recursive: true); } catch { /* temporary folder */ }
    }

    private ServerConfig Config(string name)
    {
        var folder = Path.Combine(_dataDir, name);
        Directory.CreateDirectory(folder);
        return new ServerConfig { Id = name, Name = name, FolderPath = folder };
    }

    /// <summary>Runs <paramref name="body"/> on the UI thread with dialogs recorded instead of shown.</summary>
    private static async Task WithDialogsAsync(Func<RecordingDialogs, Task> body)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var saved = Shell.Dialogs;
            var dialogs = new RecordingDialogs();
            Shell.Dialogs = dialogs;
            try { await body(dialogs); }
            finally { Shell.Dialogs = saved; }
        });
    }

    // ------------------------------------------------------------ a failed update says why

    [Fact]
    public async Task AnUpdateThatFailsForAnyReasonSaysWhy()
    {
        // Only InvalidOperationException (the checks' refusals) used to be explained; a download
        // that broke off opened the browser on the release without a word.
        await WithDialogsAsync(async dialogs =>
        {
            var main = new MainViewModel(_dataDir) { Panels = new ServerPanels() };
            await main.Updates.ReportUpdateFailureAsync(new HttpRequestException("socket reset"));

            var said = Assert.Single(dialogs.Shown);
            Assert.Equal(Localizer.Get("Err_NoConnection"), said);
        });
    }

    [Fact]
    public void UpdateNowHasNoCatchThatSkipsTheExplanation()
    {
        var source = File.ReadAllText(Path.Combine(
            LocalizationTests.RepoRoot(), "McServerLauncher", "ViewModels", "AppUpdateViewModel.cs"));
        var start = source.IndexOf("private async Task UpdateNow()", StringComparison.Ordinal);
        var end = source.IndexOf("private void ShowUpdatePhase", start, StringComparison.Ordinal);
        var body = source[start..end];

        Assert.DoesNotMatch(@"catch\s*\{", body);
        Assert.Contains("ReportUpdateFailureAsync", body);
    }

    // ------------------------------------------------------------ unsaved settings hold every close

    [Fact]
    public async Task UnsavedSettingsHoldACloseAgainOnceTheEarlierOnesAreDealtWith()
    {
        var path = Path.Combine(_dataDir, "servers.json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new[] { Config("one") }));

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var main = new MainViewModel(_dataDir) { Panels = new ServerPanels() };
            main.SelectedServer = main.Servers[0];
            main.Detail.ConfigureServerCommand.Execute(null);
            var panel = (ServerSettingsView)main.Detail.ServerSettingsPanel!;

            panel.Draft.Config.Name = "first edit";
            Assert.False(main.Detail.CloseAlreadyHeld);
            Assert.True(main.Detail.HoldCloseForUnsavedSettings());   // the first close is held
            Assert.True(main.Detail.CloseAlreadyHeld);                // the second goes ahead

            panel.Discard();
            panel.Draft.Config.Name = "second edit";

            // The window used to keep one flag for the whole run: from here on, closing lost this.
            Assert.False(main.Detail.CloseAlreadyHeld);
            Assert.True(main.Detail.HoldCloseForUnsavedSettings());
        });
    }

    // ------------------------------------------------------------ the Loader page asks again

    [Fact]
    public async Task TheLoaderPageAsksForTheVersionsAgainAfterAFailure()
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var config = Config("loader");
            var page = new McServerLauncher.Views.ServerSettings.LoaderSection(
                new McServerLauncher.Views.ServerSettings.ServerSettingsDraft(config), new ServerViewModel(config));
            var asked = 0;
            page.FetchVersions = () =>
            {
                asked++;
                throw new HttpRequestException("offline");
            };

            await page.LoadVersionsAsync();
            var retry = page.FindControl<Button>("RetryVersionsButton")!;
            Assert.True(retry.IsVisible);

            // It used to be asked once per page: offline once, offline until the page was rebuilt.
            page.FetchVersions = () =>
            {
                asked++;
                return Task.FromResult(("1.21.11", new List<MinecraftVersion>
                    { new() { Id = "1.21.11", Type = "release" } }));
            };
            await page.LoadVersionsAsync();

            Assert.Equal(2, asked);
            Assert.False(retry.IsVisible);
            Assert.Equal(1, page.FindControl<ComboBox>("VersionCombo")!.ItemCount);
        });
    }

    // ------------------------------------------------------------ copying from the console on a Mac

    [Fact]
    public void TheConsoleCopiesWithTheSystemsOwnShortcut()
    {
        static Avalonia.Input.KeyEventArgs Press(Avalonia.Input.Key key, Avalonia.Input.KeyModifiers mods) =>
            new() { Key = key, KeyModifiers = mods };

        // The Copy gestures each system reports.
        Avalonia.Input.KeyGesture[] mac = [new(Avalonia.Input.Key.C, Avalonia.Input.KeyModifiers.Meta)];
        Avalonia.Input.KeyGesture[] windows =
        [
            new(Avalonia.Input.Key.C, Avalonia.Input.KeyModifiers.Control),
            new(Avalonia.Input.Key.Insert, Avalonia.Input.KeyModifiers.Control),
        ];

        // Ctrl+C was written in: on a Mac, Cmd+C copied nothing.
        Assert.True(McServerLauncher.Views.MainWindow.IsCopy(Press(Avalonia.Input.Key.C, Avalonia.Input.KeyModifiers.Meta), mac));
        Assert.True(McServerLauncher.Views.MainWindow.IsCopy(Press(Avalonia.Input.Key.C, Avalonia.Input.KeyModifiers.Control), windows));
        Assert.False(McServerLauncher.Views.MainWindow.IsCopy(Press(Avalonia.Input.Key.C, Avalonia.Input.KeyModifiers.None), windows));
        Assert.False(McServerLauncher.Views.MainWindow.IsCopy(Press(Avalonia.Input.Key.V, Avalonia.Input.KeyModifiers.Control), windows));
    }

    // ------------------------------------------------------------ Enter and Esc in the dialogs

    /// <summary>Presses a key in a shown window, as the keyboard would.</summary>
    private static void Press(Window window, Avalonia.Input.Key key, Avalonia.Input.PhysicalKey physical)
    {
        Avalonia.Headless.HeadlessWindowExtensions.KeyPress(window, key, Avalonia.Input.RawInputModifiers.None, physical, null);
        if (window.IsVisible)   // a key that closed the window has nothing left to be released on
            Avalonia.Headless.HeadlessWindowExtensions.KeyRelease(window, key, Avalonia.Input.RawInputModifiers.None, physical, null);
        AvaloniaFixture.Pump();
    }

    [Theory]
    [InlineData(true, Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter, true)]
    [InlineData(true, Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape, false)]
    [InlineData(false, Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter, true)]
    [InlineData(false, Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape, true)]
    public void AMessageAnswersToEnterAndEsc(bool confirm, Avalonia.Input.Key key,
        Avalonia.Input.PhysicalKey physical, bool expected)
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var (window, answer) = McServerLauncher.Views.MessageBox.Build("Message", "Title", confirm);
            window.Show();
            Press(window, key, physical);

            // Both keys used to do nothing: the mouse was the only way to answer.
            Assert.True(answer.IsCompleted);
            Assert.Equal(expected, answer.Result);
        });
    }

    [Fact]
    public void DeletingAServerIsCancelledWithEscAndNeverDoneWithEnter()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var dialog = new McServerLauncher.Views.DeleteServerDialog("survival", _dataDir);
            AvaloniaFixture.WithoutIcons(dialog);
            dialog.Show();

            Press(dialog, Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
            Assert.True(dialog.IsVisible);   // Enter deletes nothing

            Press(dialog, Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
            Assert.False(dialog.IsVisible);
        });
    }

    // ------------------------------------------------------------ the memory preview counts mods once

    [Fact]
    public void TypingJavaArgumentsDoesNotCountTheModsAgainOnEveryKey()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var config = Config("modded");
            config.Type = ServerType.Fabric;
            var draft = new McServerLauncher.Views.ServerSettings.ServerSettingsDraft(config);
            var page = new McServerLauncher.Views.ServerSettings.PerformanceSection(draft);
            var counted = 0;
            page.CountMods = _ => { counted++; return 3; };
            page.Reload();
            counted = 0;

            foreach (var typed in new[] { "-", "-X", "-XX", "-XX:", "-XX:+Use" })
                draft.Config.ExtraJvmArgs = typed;

            // Each key used to list the mods folder again, on the UI thread.
            Assert.Equal(0, counted);

            draft.Config.FolderPath = Config("elsewhere").FolderPath;
            draft.Config.ExtraJvmArgs = "-XX:+UseG1GC";
            Assert.Equal(1, counted);   // another folder is counted afresh
        });
    }

    // ------------------------------------------------------------ the Appearance page lets old icons go

    [Fact]
    public void APictureThatIsReplacedIsLetGoOnceNothingShowsIt()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var config = Config("pictures");
            var page = new McServerLauncher.Views.ServerSettings.AppearanceSection(
                new McServerLauncher.Views.ServerSettings.ServerSettingsDraft(config), () => false);
            var released = new List<Avalonia.Media.Imaging.Bitmap>();
            page.DisposeIcon = released.Add;
            static Avalonia.Media.Imaging.Bitmap Picture() =>
                new Avalonia.Media.Imaging.WriteableBitmap(new Avalonia.PixelSize(64, 64), new Avalonia.Vector(96, 96));

            var first = Picture();
            var second = Picture();
            page.ShowIcon(first);
            page.ShowIcon(second);

            // Each picture used to be left to the garbage collector, its pixels outside its reach.
            Assert.Equal([first], released);
            Assert.Same(second, page.FindControl<Image>("IconImage")!.Source);

            page.ShowIcon(null);
            Assert.Equal([first, second], released);
        });
    }

    // ------------------------------------------------------------ a failing setup step stops nothing else

    [Fact]
    public async Task ANewServersSetupStepThatFailsSaysSoAndTheNextOnesStillRun()
    {
        ServerViewModel? server = null;
        var ran = new List<string>();
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            server = new ServerViewModel(Config("fresh"));
            await NewServerSetup.SetUpStepAsync(server, () =>
            {
                ran.Add("crossplay");
                throw new HttpRequestException("socket reset");
            });
            await NewServerSetup.SetUpStepAsync(server, () =>
            {
                ran.Add("multi-version");
                return Task.CompletedTask;
            });
        });
        Dispatcher.UIThread.Invoke(AvaloniaFixture.Pump);

        // The first failure used to skip everything after it, the first start too, without a word.
        Assert.Equal(["crossplay", "multi-version"], ran);
        Dispatcher.UIThread.Invoke(() => Assert.Contains(server!.Console.ConsoleLines, line =>
            line.Text.EndsWith(Localizer.Format("Msg_NewServerStepFailedFmt", Localizer.Get("Err_NoConnection")),
                StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task TheFirstStartIsNotAskedOfAServerThatIsOnAlready(bool startedMeanwhile, bool starts)
    {
        var started = false;
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var config = Config("fresh");
            var server = new ServerViewModel(config);
            server.PropertyChanged += (_, e) =>
                started |= e.PropertyName == nameof(ServerViewModel.IsPreparing) && server.IsPreparing;

            // The step waits for an answer about Playit, and "Start" is on screen all that time.
            await NewServerSetup.RunAsync(server, new NewServerResult(config, true, AutoStart: true, CreateTunnel: true),
                () =>
                {
                    if (startedMeanwhile) server.State = ServerState.Running;
                    return Task.FromResult<string?>(null);
                }, () => { });
        });

        Assert.Equal(starts, started);
    }

    [Fact]
    public void EverySetupStepOfANewServerRunsOnItsOwn()
    {
        var source = File.ReadAllText(Path.Combine(
            LocalizationTests.RepoRoot(), "McServerLauncher", "ViewModels", "NewServerSetup.cs"));
        var start = source.IndexOf("internal static async Task RunAsync", StringComparison.Ordinal);
        var end = source.IndexOf("// First launch", start, StringComparison.Ordinal);
        var body = source[start..end];

        // No step awaited straight in the method's own body, where its failure ends the rest.
        Assert.DoesNotMatch(@"(?m)^ {12}(await )?vm\.\w+Async", body);
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(body, @"await SetUpStepAsync\(vm,").Count);
    }

    // ------------------------------------------------------------ the performance page's rows answer failures

    [Fact]
    public async Task ASolutionThatFailsSaysWhyInItsRow()
    {
        var row = new SolutionRow("Lower the view distance", "", "Apply",
            () => throw FileInUse());

        // It used to escape the button as an unhandled error, the row back to its button.
        await row.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(Localizer.Format("Sol_FailedFmt", Localizer.Get("Err_FileInUse")), row.State);
        Assert.False(row.IsBusy);
    }

    [Fact]
    public async Task AModThatCannotBeCheckedSaysSoInsteadOfCheckingForever()
    {
        var row = new SolutionRow("Lithium", "", "Install", null);
        row.SetState(Localizer.Get("Sol_Checking"));

        var (version, failed) = await PerformanceSolutionsViewModel.CheckAsync(row,
            () => throw new HttpRequestException("offline"));

        Assert.Null(version);
        Assert.True(failed);
        Assert.Equal(Localizer.Format("Sol_CheckFailedFmt", Localizer.Get("Err_NoConnection")), row.State);
    }

    // ------------------------------------------------------------ a crash just before closing starts nothing

    [Fact]
    public async Task ACrashJustBeforeTheAppClosesDoesNotRestartTheServerAfterIt()
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var server = new ServerViewModel(Config("crashy"));
            var pause = new TaskCompletionSource();
            server.AutoRestartWait = () => pause.Task;
            var startAttempted = false;
            server.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ServerViewModel.IsPreparing) && server.IsPreparing) startAttempted = true;
            };

            var crash = server.HandleUnexpectedExitAsync(1);   // waiting out its pause
            await server.ShutdownAsync();                      // the app closes meanwhile
            pause.SetResult();
            await crash;

            // The restart used to count shutdowns from after its pause, and went on to launch.
            Assert.False(startAttempted);
        });
    }

    // ------------------------------------------------------------ Restart starts as fresh as Start

    [Fact]
    public void RestartForgetsTheLastRunsWarningsLikeStartAndCatchesAFailedStop()
    {
        var source = File.ReadAllText(Path.Combine(
            LocalizationTests.RepoRoot(), "McServerLauncher", "ViewModels", "ServerViewModel.cs"));
        string Body(string signature)
        {
            var start = source.IndexOf(signature, StringComparison.Ordinal);
            var end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
            return source[start..end];
        }

        // It reset only the crash budget: a start judged hopeless stayed hopeless after a Restart.
        Assert.Contains("ForgetLastStartsWarnings();", Body("private async Task Restart()"));
        Assert.Contains("ForgetLastStartsWarnings();", Body("private async Task Start()"));
        Assert.Contains("catch (Exception ex)", Body("private async Task Restart()"));
        Assert.Contains("_startFailureIsFinal = false;", Body("private void ForgetLastStartsWarnings()"));
    }

    // ------------------------------------------------------------ failures that went unseen

    /// <summary>A full disk as this system reports it: the code differs between Windows and Unix.</summary>
    private static IOException DiskFull() => OperatingSystem.IsWindows()
        ? new IOException("There is not enough space on the disk.", unchecked((int)0x80070070))
        : new IOException("No space left on device", 28);   // ENOSPC

    /// <summary>A file another program holds, as this system reports it.</summary>
    private static IOException FileInUse() => OperatingSystem.IsWindows()
        ? new IOException("The file is in use.", unchecked((int)0x80070020))
        : new IOException("Device or resource busy", 16);   // EBUSY


    [Fact]
    public void ASettingThatCannotBeSavedSaysSoOnThePage()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var vm = new SettingsViewModel(null, new AppSettings(), new AppSettingsService(), () => { }, () => { })
            {
                SaveOverride = _ => throw DiskFull(),
            };

            // A write that failed used to escape the setter, the page still looking saved.
            vm.MinimizeToTray = !vm.MinimizeToTray;

            Assert.True(vm.HasSaveProblem);
            Assert.Equal(Localizer.Format("Settings_NotSavedFmt", Localizer.Get("Err_DiskFull")), vm.SaveProblem);

            vm.SaveOverride = _ => { };
            vm.MinimizeToTray = !vm.MinimizeToTray;
            Assert.False(vm.HasSaveProblem);
        });
    }

    // ------------------------------------------------------------ language and update checks

    [Fact]
    public async Task GoingBackToTheLanguageOnScreenDoesNotAskToRestart()
    {
        await WithDialogsAsync(dialogs =>
        {
            var main = new MainViewModel(_dataDir) { Panels = new ServerPanels() };
            var showing = main.SelectedLanguage!;
            var other = main.Languages.First(l => l != showing);

            main.SelectedLanguage = other;
            Assert.Single(dialogs.Shown);        // a restart is needed for this one, and it is declined

            main.SelectedLanguage = showing;
            // It compared with the saved setting, and asked to restart into the language already shown.
            Assert.Single(dialogs.Shown);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void ThePeriodicUpdateCheckLeavesAnUpdateInProgressAlone()
    {
        var source = File.ReadAllText(Path.Combine(
            LocalizationTests.RepoRoot(), "McServerLauncher", "ViewModels", "AppUpdateViewModel.cs"));
        var start = source.IndexOf("private async Task CheckForUpdatesAsync", StringComparison.Ordinal);
        var firstAwait = source.IndexOf("await ", start, StringComparison.Ordinal);

        Assert.Contains("if (IsUpdating) return;", source[start..firstAwait]);
    }

    // ------------------------------------------------------------ the history is measured off the UI thread

    [Fact]
    public async Task ThePlayersPageMeasuresTheHistoryAwayFromTheWindow()
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var vm = new SettingsViewModel(null, new AppSettings(), new AppSettingsService(), () => { }, () => { })
            {
                SaveOverride = _ => { },
            };
            bool? onUiThread = null;
            vm.MeasureHistory = () =>
            {
                onUiThread = Dispatcher.UIThread.CheckAccess();
                return 2048;
            };

            await vm.MeasureHistoryAsync();

            // The getter the binding read added it up on the UI thread, each time the page opened.
            Assert.False(onUiThread);
            Assert.Equal(Localizer.Format("History_SizeFmt", ByteSize.Format(2048)), vm.HistorySizeText);
        });
    }

    // ------------------------------------------------------------ typing a colour waits for a pause

    [Fact]
    public void TypingAColourSavesAndRepaintsOnceTypingPauses()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var saves = 0;
            var repaints = 0;
            var vm = new SettingsViewModel(null, new AppSettings(), new AppSettingsService(), () => repaints++, () => { })
            {
                SaveOverride = _ => saves++,
            };

            foreach (var typed in new[] { "#", "#1", "#12", "#123", "#1234", "#12345", "#123456" })
                vm.ConsoleChatColor = typed;

            // Each length that was already a colour used to repaint every console and save.
            Assert.Equal(0, saves);
            Assert.Equal(0, repaints);

            vm.CommitColours();   // what the pause, or leaving the page, does
            Assert.Equal(1, saves);
            Assert.Equal(1, repaints);
            vm.CommitColours();
            Assert.Equal(1, saves);   // nothing waiting the second time
        });
    }

    // ------------------------------------------------------------ a shortened toast keeps whole characters

    [Fact]
    public void ShorteningANoticeNeverHalvesAnEmoji()
    {
        // 158 letters, then an emoji (two chars) across the cut at 159.
        var text = new string('a', 158) + "\U0001F525" + " and the rest of the notice";

        var shortened = NewsFeedWatcher.Shorten(text, 160);

        // The cut used to keep the emoji's first half, which Windows draws as a box.
        Assert.Equal(new string('a', 158) + "…", shortened);
    }

    // ------------------------------------------------------------ player limit and units

    [Fact]
    public void ANegativePlayerLimitShowsAsNoPlaces()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var config = Config("negative");
            File.WriteAllText(config.PropertiesPath, "max-players=-5\n");

            var server = new ServerViewModel(config);

            Assert.Equal("0/0", server.PlayerCountText);   // it said "0/-5"
        });
    }

    [Fact]
    public void SizesAndTimesAreWrittenTheWayTheLanguageWritesThem()
    {
        var (ui, culture) = (System.Globalization.CultureInfo.CurrentUICulture, System.Globalization.CultureInfo.CurrentCulture);
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.CurrentCulture =
                new System.Globalization.CultureInfo("fr-FR");

            // French counts octets; the unit used to be English whatever the language.
            Assert.Equal("5 Mo", ByteSize.Format(5L * 1024 * 1024));
            Assert.Equal("2 h 3 min 4 s", ServerResourcesViewModel.FormatUptime(new TimeSpan(2, 3, 4)));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = ui;
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    // ------------------------------------------------------------ the folder and Playit switch redo what follows them

    [Fact]
    public void MovingTheFolderOrSwitchingPlayitLooksAtTheFirewallAndTunnelsAgain()
    {
        var folder = ServerConfigEffects.All.Single(r => r.ConfigProperty == nameof(ServerConfig.FolderPath));
        Assert.True(folder.Effects.HasFlag(ConfigEffect.RecheckFirewall));
        Assert.True(folder.Effects.HasFlag(ConfigEffect.RefreshTunnels));

        Dispatcher.UIThread.Invoke(() =>
        {
            var config = Config("tunnelled");
            config.CrossplayEnabled = true;
            config.BedrockPort = 19132;
            config.PlayitEnabled = true;
            var server = new ServerViewModel(config);
            Assert.Equal(BedrockAddressState.Waiting, server.Crossplay.BedrockState);

            config.PlayitEnabled = false;

            // Without a tunnel there is no address to wait for; it kept waiting until the next poll.
            Assert.Equal(BedrockAddressState.LocalOnly, server.Crossplay.BedrockState);
        });
    }

    // ------------------------------------------------------------ what the review of this branch found

    [Fact]
    public void ANoteThatNowNamesAnotherServerRedrawsTheList()
    {
        var a = new ServerFact("A", "Paper", false, null);
        var b = new ServerFact("B", "Paper", false, null);
        ReleaseNote first = null!, second = null!;   // compared by reference; nothing reads them here
        NewsEntry Entry(IReadOnlyList<ServerFact> one, IReadOnlyList<ServerFact> two) => new("v1", null,
            [new NoteFit(first, one), new NoteFit(second, two)], null, NewsTag.New);

        // The same two servers named in all, but by other notes: it compared only the total.
        Assert.False(NewsViewModel.SameEntries([Entry([a, b], [])], [Entry([a], [b])]));
        Assert.True(NewsViewModel.SameEntries([Entry([a], [b])], [Entry([a], [b])]));
    }

    [Fact]
    public async Task ALanguageThatCannotBeSavedSaysSoOnThePage()
    {
        await WithDialogsAsync(_ =>
        {
            var main = new MainViewModel(_dataDir) { Panels = new ServerPanels() };
            main.Settings.SaveOverride = _ => throw DiskFull();
            var other = main.Languages.First(l => l != main.SelectedLanguage);

            main.SelectedLanguage = other;

            // It saved straight to the file and dropped the answer.
            Assert.True(main.Settings.HasSaveProblem);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void AColourStillWaitingIsSavedWhenTheWindowCloses()
    {
        var source = File.ReadAllText(Path.Combine(
            LocalizationTests.RepoRoot(), "McServerLauncher", "Views", "MainWindow.axaml.cs"));
        var start = source.IndexOf("protected override async void OnClosing", StringComparison.Ordinal);
        var decision = source.IndexOf("CloseDecision.Next", start, StringComparison.Ordinal);

        // Before anything decides whether this close hides, waits or quits.
        Assert.Contains("Settings.CommitColours();", source[start..decision]);
    }
}

using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using McServerLauncher.Controls;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The strip and what it is bound to. The views do not compile their bindings, so a name that is wrong
/// in the control shows nothing and says nothing: these look at what is on screen.
/// </summary>
[Collection("avalonia")]
public sealed class NoticeStripTests
{
    private readonly AvaloniaFixture _ui;

    public NoticeStripTests(AvaloniaFixture ui) => _ui = ui;

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().First(c => c.Name == name);

    private void OnStrip(Action<NoticeStrip, NoticeViewModel> check, string? title = null) =>
        _ui.Run(() =>
        {
            var notice = new NoticeViewModel();
            var strip = new NoticeStrip { DataContext = notice };
            if (title is not null) strip.Title = title;
            AvaloniaFixture.WithoutIcons(strip);
            var window = new Window { Content = strip };
            window.Show();
            try { check(strip, notice); }
            finally { window.Close(); }
        });

    [Fact]
    public void ItIsThereOnlyWhileThereIsSomethingToSay() =>
        OnStrip((strip, notice) =>
        {
            Assert.False(strip.IsVisible);

            notice.Say("The port is taken", "New server");

            Assert.True(strip.IsVisible);
            Assert.Equal("New server", Named<TextBlock>(strip, "Heading").Text);
            Assert.Equal("The port is taken", Named<TextBlock>(strip, "Message").Text);
            Assert.True(Named<Button>(strip, "CloseButton").IsVisible);

            Named<Button>(strip, "CloseButton").Command!.Execute(null);
            Assert.False(strip.IsVisible);
        });

    [Fact]
    public void ATitleSetOnTheStripWinsOverTheNotices() =>
        OnStrip((strip, notice) =>
        {
            notice.Say("something");

            Assert.Equal("Playit", Named<TextBlock>(strip, "Heading").Text);
        }, title: "Playit");

    [Theory]
    [InlineData("YesButton", true)]
    [InlineData("NoButton", false)]
    public void AQuestionIsAnsweredByItsButtons(string button, bool expected) =>
        OnStrip((strip, notice) =>
        {
            var answer = notice.AskAsync("Use it?", "Folder", "Use this folder", "Choose another");

            Assert.Equal("Use this folder", Named<Button>(strip, "YesButton").Content);
            Assert.Equal("Choose another", Named<Button>(strip, "NoButton").Content);
            Assert.False(Named<Button>(strip, "CloseButton").IsVisible);

            Named<Button>(strip, button).Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.True(answer.IsCompletedSuccessfully);
            Assert.Equal(expected, answer.Result);
            Assert.False(strip.IsVisible);
        });

    [Fact]
    public void SayingSomethingElseAnswersAWaitingQuestionNo() =>
        _ui.Run(() =>
        {
            var notice = new NoticeViewModel();
            var answer = notice.AskAsync("Use it?", "Folder", "Yes", "No");

            notice.Say("The port is taken");

            Assert.True(answer.IsCompletedSuccessfully);
            Assert.False(answer.Result);
            Assert.False(notice.IsQuestion);
        });
}

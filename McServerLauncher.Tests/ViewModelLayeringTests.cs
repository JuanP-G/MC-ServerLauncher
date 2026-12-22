using System.Text.RegularExpressions;

namespace McServerLauncher.Tests;

/// <summary>
/// A view model asks for what it needs shown and builds none of it: the views and dialogs are made
/// behind <c>IServerPanels</c> and <c>IDialogService</c>.
/// </summary>
public sealed class ViewModelLayeringTests
{
    [Fact]
    public void NoViewModelMakesAViewOrADialog()
    {
        var folder = Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher", "ViewModels");
        var made = Directory.EnumerateFiles(folder, "*.cs")
            // The adapter behind IDialogService: making dialogs is what it is for.
            .Where(file => Path.GetFileName(file) != "Dialogs.cs")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"new \w+(View|Dialog|Window)\(")
                .Select(match => $"{Path.GetFileName(file)}: {match.Value}"));

        Assert.Empty(made);
    }
}

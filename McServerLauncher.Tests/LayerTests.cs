using System.Text.RegularExpressions;

namespace McServerLauncher.Tests;

/// <summary>
/// Which folder of the app may use which. The arrows only point inwards: views use view models, view
/// models use services, services use models.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Owed"/> lists what breaks a rule today. It can only shrink: a new break fails, and so does
/// an entry that is no longer true, so whoever removes one takes it off the list in the same commit.
/// </para>
/// <para>
/// It reads the source and not the compiled app, because what one method body uses is not in the
/// metadata reflection sees. Comments and strings are left out first.
/// </para>
/// </remarks>
public sealed partial class LayerTests
{
    private static readonly string[] Layers =
        ["Localization", "Models", "Services", "ViewModels", "Behaviors", "Controls", "Converters", "Views"];

    /// <summary>The other layers each one may use. <c>Views</c> may use all of them.</summary>
    private static readonly Dictionary<string, string[]> MayUse = new()
    {
        ["Localization"] = [],
        ["Models"] = ["Localization"],
        ["Services"] = ["Localization", "Models"],
        ["ViewModels"] = ["Localization", "Models", "Services"],
        ["Behaviors"] = ["Localization", "Models", "Services", "Controls"],
        ["Controls"] = ["Localization", "Models", "Services", "Behaviors"],
        ["Converters"] = ["Localization", "Models", "Services", "ViewModels"],
        ["Views"] = Layers,
    };

    /// <summary>
    /// What a layer may not take from Avalonia. Below the view models, nothing; a view model may use its
    /// colours and its dispatcher, but no control and no file picker.
    /// </summary>
    private static readonly Dictionary<string, Regex> ForbiddenAvalonia = new()
    {
        // Not Localization: it holds the XAML markup extension that puts a text in a view.
        ["Models"] = AnyAvalonia(),
        ["Services"] = AnyAvalonia(),
        ["ViewModels"] = ScreenAvalonia(),
    };

    private static readonly string[] Owed =
    [
        "Models/AppSettings.cs -> Services",
        "Models/NotificationSettings.cs -> Services",
        "Services/AppWindows.cs -> Avalonia",
        "Services/ColorPalette.cs -> Avalonia",
        "Services/GifFrames.cs -> Avalonia",
        "Services/ImageCache.cs -> Avalonia",
        "Services/TunnelAddressSync.cs -> ViewModels",
        "ViewModels/AppUpdateViewModel.cs -> Views",
        "ViewModels/BoolOpacityConverter.cs -> a value converter",
        "ViewModels/ConsoleBrushConverter.cs -> a value converter",
        "ViewModels/ConsoleHighlightConverter.cs -> Avalonia",
        "ViewModels/ConsoleHighlightConverter.cs -> a value converter",
        "ViewModels/DetailAreaViewModel.cs -> Views",
        "ViewModels/Dialogs.cs -> Avalonia",
        "ViewModels/Dialogs.cs -> Views",
        "ViewModels/Dialogs.cs -> makes a view",
        "ViewModels/DiscordPresenceController.cs -> Views",
        "ViewModels/HexBrushConverter.cs -> a value converter",
        "ViewModels/MainViewModel.cs -> Avalonia",
        "ViewModels/MainViewModel.cs -> Views",
        "ViewModels/NewServerSetup.cs -> Views",
        "ViewModels/NewsFeedWatcher.cs -> Views",
        "ViewModels/NoticeBrushConverter.cs -> a value converter",
        "ViewModels/ServerPanels.cs -> Views",
        "ViewModels/ServerViewModel.cs -> Views",
        "ViewModels/SettingsViewModel.cs -> Views",
        "ViewModels/TunnelsViewModel.cs -> Avalonia",
        "ViewModels/TunnelsViewModel.cs -> Views",
        "ViewModels/WholeNumberConverter.cs -> a value converter",
    ];

    [Fact]
    public void NoLayerReachesOutwards()
    {
        var found = Sources().SelectMany(Breaks).Order(StringComparer.Ordinal).ToList();

        var added = found.Except(Owed).ToList();
        var paid = Owed.Except(found).ToList();

        Assert.True(added.Count == 0 && paid.Count == 0,
            $"New breaks of the layers (move the code, do not add them to the list):\n  {string.Join("\n  ", added)}\n" +
            $"No longer true (take them off the list):\n  {string.Join("\n  ", paid)}");
    }

    [Fact]
    public void EveryFolderWithCodeIsOneOfTheLayers()
    {
        // A new folder is a new layer: without saying what it may use, nothing in it would be checked.
        var app = System.IO.Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher");
        var folders = Directory.EnumerateDirectories(app)
            .Where(folder => System.IO.Path.GetFileName(folder) is not ("bin" or "obj"))
            .Where(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories).Any())
            .Select(folder => System.IO.Path.GetFileName(folder));

        Assert.Empty(folders.Except(Layers));
    }

    [Fact]
    public void EveryFileSaysTheNamespaceOfItsFolder()
    {
        // A file that sits in one layer and names another would slip past the rule above.
        var astray = Sources()
            .Where(source => !NamespaceLine().Match(source.Code).Groups[1].Value
                .StartsWith("McServerLauncher." + source.Layer, StringComparison.Ordinal))
            .Select(source => source.Path);

        Assert.Empty(astray);
    }

    [Theory]
    [InlineData("using McServerLauncher.Views;", "Views")]
    [InlineData("var x = Views.MessageBox.Show();", "Views")]
    [InlineData("var dialog = new Views.PlayitApiKeyDialog();", "Views")]
    [InlineData("string s = McServerLauncher.Services.ConsoleColors.DefaultChat;", "Services")]
    [InlineData("// Views.MessageBox is only named here", null)]
    [InlineData("var path = \"Views.axaml\";", null)]
    [InlineData("panel.Controls.Add(child);", null)]
    public void WhatCountsAsUsingALayer(string line, string? expected)
    {
        var used = LayerName().Matches(CommentsAndStrings().Replace(line, " ")).Select(NamedBy);

        Assert.Equal(expected is null ? [] : [expected], used);
    }

    private static string NamedBy(Match match) => match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;

    private sealed record Source(string Layer, string Path, string Code);

    private static IEnumerable<Source> Sources()
    {
        var app = System.IO.Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher");
        return from layer in Layers
               where Directory.Exists(System.IO.Path.Combine(app, layer))
               from file in Directory.EnumerateFiles(System.IO.Path.Combine(app, layer), "*.cs", SearchOption.AllDirectories)
               select new Source(layer, System.IO.Path.GetRelativePath(app, file).Replace('\\', '/'),
                   CommentsAndStrings().Replace(File.ReadAllText(file), " "));
    }

    private static IEnumerable<string> Breaks(Source source)
    {
        var others = LayerName().Matches(source.Code).Select(NamedBy)
            .Where(used => used != source.Layer && !MayUse[source.Layer].Contains(used))
            .Distinct();
        foreach (var used in others) yield return $"{source.Path} -> {used}";

        if (ForbiddenAvalonia.TryGetValue(source.Layer, out var forbidden) && forbidden.IsMatch(source.Code))
            yield return $"{source.Path} -> Avalonia";

        if (source.Layer != "ViewModels") yield break;
        if (ConverterType().IsMatch(source.Code)) yield return $"{source.Path} -> a value converter";
        if (MadeView().IsMatch(source.Code)) yield return $"{source.Path} -> makes a view";
    }

    /// <summary>A layer named as a namespace: in a using, or in front of a type.</summary>
    [GeneratedRegex(@"(?<![\w.])(?:McServerLauncher\.)?(Localization|Models|Services|ViewModels|Behaviors|Controls|Converters|Views)(?=;|\.[A-Z]\w*(?![\w(]))"
        + @"|(?<=\bnew\s+(?:McServerLauncher\.)?)(Localization|Models|Services|ViewModels|Behaviors|Controls|Converters|Views)(?=\.[A-Z])")]
    private static partial Regex LayerName();

    [GeneratedRegex("\"\"\"[\\s\\S]*?\"\"\"|@\"(?:\"\"|[^\"])*\"|\"(?:\\\\.|[^\"\\\\\\n])*\"|//[^\\n]*|/\\*[\\s\\S]*?\\*/")]
    private static partial Regex CommentsAndStrings();

    [GeneratedRegex(@"\bAvalonia\b")]
    private static partial Regex AnyAvalonia();

    [GeneratedRegex(@"\bAvalonia\.(?:Controls|Platform\.Storage)\b")]
    private static partial Regex ScreenAvalonia();

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex NamespaceLine();

    [GeneratedRegex(@":[^{;]*\bI(?:Multi)?ValueConverter\b")]
    private static partial Regex ConverterType();

    [GeneratedRegex(@"\bnew\s+\w+(?:View|Dialog|Window)\s*\(")]
    private static partial Regex MadeView();
}

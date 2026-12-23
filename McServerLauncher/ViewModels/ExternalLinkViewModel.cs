using FluentIcons.Common;

namespace McServerLauncher.ViewModels;

/// <summary>An external link shown in the details page (source, wiki, Discord…).</summary>
public class ExternalLinkViewModel
{
    public string Label { get; }

    public string Url { get; }

    /// <summary>Icon drawn next to the label, so the links are scannable at a glance.</summary>
    public Icon Icon { get; }

    public ExternalLinkViewModel(string label, string url, Icon icon)
    {
        Label = label;
        Url = url;
        Icon = icon;
    }
}

using System.Globalization;
using System.IO;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>A numbered step of an article.</summary>
public sealed record NewsStepViewModel(int Number, string Text)
{
    public string Marker => Number + ".";
}

/// <summary>A heading and its paragraph.</summary>
public sealed record NewsSectionViewModel(string Heading, string Body);

/// <summary>A link to a pull request, as a small button.</summary>
public sealed partial class NewsPullRequestViewModel : ObservableObject
{
    private readonly int _number;
    private readonly Action<string?> _openLink;

    public NewsPullRequestViewModel(int number, Action<string?> openLink)
    {
        _number = number;
        _openLink = openLink;
    }

    public string Label => "#" + _number.ToString(CultureInfo.InvariantCulture);

    [RelayCommand]
    private void Open() => _openLink(ReleaseLinks.PullRequest(_number));
}

/// <summary>One file of a change: what it does, how, why, and where to see it.</summary>
public sealed partial class NewsChangeViewModel : ObservableObject
{
    private readonly CodeChange _change;
    private readonly Version _version;
    private readonly Action<string?> _openLink;

    public NewsChangeViewModel(CodeChange change, Version version, Action<string?> openLink)
    {
        _change = change;
        _version = version;
        _openLink = openLink;
    }

    public string File => _change.File;
    public bool IsNew => _change.Status == CodeChangeStatus.New;
    public string StatusText => Localizer.Get(IsNew ? "News_ChangeNew" : "News_ChangeModified");
    public string What => _change.What.Current;
    public string How => _change.How.Current;
    public string Why => _change.Why.Current;
    public bool HasPr => _change.Pr is not null;
    public string PrText => _change.Pr is { } pr ? Localizer.Format("News_ViewChangeFmt", pr) : string.Empty;

    /// <summary>The file as the release shipped it, on GitHub.</summary>
    [RelayCommand]
    private void OpenFile() => _openLink(ReleaseLinks.File(_version, _change.File));

    /// <summary>What the pull request changed, file by file.</summary>
    [RelayCommand]
    private void OpenChange()
    {
        if (_change.Pr is { } pr) _openLink(ReleaseLinks.PullRequestFiles(pr));
    }
}

/// <summary>A picture of an article: a still, an animation (shown as its first frame) or a before and an after.</summary>
public sealed partial class NewsMediaViewModel : ObservableObject
{
    private readonly ReleaseMedia _media;
    private readonly Version _version;
    private IImage? _first;
    private IImage? _second;
    private bool _loaded;

    public NewsMediaViewModel(ReleaseMedia media, Version version)
    {
        _media = media;
        _version = version;
    }

    public string Caption => _media.Caption.Current;
    public bool IsCompare => _media.Kind == ReleaseMediaKind.Compare;
    public bool IsGif => _media.Kind == ReleaseMediaKind.Gif;
    public bool IsSingle => !IsCompare && !IsGif;

    /// <summary>The pictures of an animation, which <see cref="Controls.AnimatedPicture"/> plays.</summary>
    public IReadOnlyList<GifFrame> Frames
    {
        get { Load(); return _frames; }
    }

    private IReadOnlyList<GifFrame> _frames = [];

    /// <summary>Where the bar of a before and an after is, from 0 (all "after") to 100 (all "before").</summary>
    [ObservableProperty]
    private double _position = 50;

    /// <summary>The picture, or the "before" of a comparison.</summary>
    public IImage? First
    {
        get { Load(); return _first; }
    }

    /// <summary>The "after" of a comparison.</summary>
    public IImage? Second
    {
        get { Load(); return _second; }
    }

    public bool HasImage => First is not null && (!IsCompare || Second is not null);

    /// <summary>
    /// Where a release keeps its pictures, inside the app: in the folder of the language when a
    /// recording shows the app's text, otherwise next to the rest.
    /// </summary>
    internal static Uri AssetUri(Version version, string file) =>
        Candidates(version, file).FirstOrDefault(Exists) ?? Candidates(version, file).Last();

    private static IEnumerable<Uri> Candidates(Version version, string file)
    {
        var folder = $"avares://McServerLauncher/Resources/Releases/Media/{Changelog.Format(version)}/";
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        yield return new Uri($"{folder}{language}/{file}");
        yield return new Uri($"{folder}en/{file}");
        yield return new Uri($"{folder}{file}");
    }

    private static bool Exists(Uri uri) => AssetLoader.Exists(uri);

    private void Load()
    {
        if (_loaded) return;
        _loaded = true;
        if (IsGif)
        {
            try
            {
                using var stream = AssetLoader.Open(AssetUri(_version, _media.File));
                _frames = GifFrames.Read(stream);
            }
            catch (Exception ex) when (ex is IOException or FileNotFoundException or ArgumentException) { }
            _first = _frames.Count > 0 ? _frames[0].Image : null;
            return;
        }

        _first = Open(_media.File);
        _second = _media.AfterFile is null ? null : Open(_media.AfterFile);
    }

    private IImage? Open(string file)
    {
        try
        {
            using var stream = AssetLoader.Open(AssetUri(_version, file));
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is IOException or FileNotFoundException or ArgumentException)
        {
            // A picture that is missing leaves the article without it: the words are the news.
            return null;
        }
    }
}

/// <summary>
/// One entry of the News list and, when selected, the article beside it: a notice, a change of a
/// release explained, or a release that only has plain text.
/// </summary>
public sealed partial class NewsEntryViewModel : ObservableObject
{
    private readonly NewsEntry _entry;
    private readonly Action<string?> _openLink;

    public NewsEntryViewModel(NewsEntry entry, bool marked, Action<string?> openLink)
    {
        _entry = entry;
        _openLink = openLink;
        _showDot = marked;

        if (entry.Note is { } note && entry.Release is { } release)
        {
            Sections = note.Sections
                .Select(s => new NewsSectionViewModel(s.Heading.Current, s.Body.Current)).ToList();
            Steps = note.Steps?.Items.Select((t, i) => new NewsStepViewModel(i + 1, t.Current)).ToList() ?? [];
            Changes = note.Changes.Select(c => new NewsChangeViewModel(c, release.Version, openLink)).ToList();
            PullRequests = note.Prs.Select(n => new NewsPullRequestViewModel(n, openLink)).ToList();
            Media = note.Media.Select(m => new NewsMediaViewModel(m, release.Version)).ToList();
        }
    }

    public NewsEntry Entry => _entry;
    public string Key => _entry.Key;

    // ---- the list row ----

    public string Title => _entry switch
    {
        { Note: { } note } => note.Title.Current,
        { Notice: { } notice } => notice.Text.Title,
        _ => Localizer.Format("News_VersionFmt", _entry.Release!.Value.Label),
    };

    /// <summary>"Version 1.23.4 · 4 Dec 2026", or the date of a notice.</summary>
    public string Meta
    {
        get
        {
            if (_entry.Notice is { } notice) return notice.Item.From.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentUICulture);
            var label = _entry.Release!.Value.Label;
            return _entry.Release.Value.Structured is { } notes
                ? label + " · " + notes.Date.ToString("d MMM yyyy", CultureInfo.CurrentUICulture)
                : label;
        }
    }

    /// <summary>The words "Notices" or "Versions" above the first entry of each, in the list.</summary>
    public bool IsNotice => _entry.Notice is not null;

    public string KindText => _entry switch
    {
        { Note: { } note } => note.Kind switch
        {
            ReleaseNoteKind.Feature => Localizer.Get("News_KindFeature"),
            ReleaseNoteKind.Improvement => Localizer.Get("News_KindImprovement"),
            ReleaseNoteKind.Fix => Localizer.Get("News_KindFix"),
            _ => Localizer.Get("News_KindSecurity"),
        },
        { Notice: { } notice } => notice.Item.Kind switch
        {
            NewsKind.Incident => Localizer.Get("News_KindIncident"),
            NewsKind.Security => Localizer.Get("News_KindSecurity"),
            _ => Localizer.Get("News_KindTip"),
        },
        _ => Localizer.Get("News_KindVersion"),
    };

    // The colour of the tag and of the band behind the article: green for what is new, blue for a
    // correction, red for security, amber for what is going on now, and nothing for the older text.
    public bool IsFeat => _entry.Note is { Kind: ReleaseNoteKind.Feature or ReleaseNoteKind.Improvement };
    public bool IsFix => _entry.Note is { Kind: ReleaseNoteKind.Fix };
    public bool IsSec => _entry.Note is { Kind: ReleaseNoteKind.Security } || _entry.Notice is { Resolved: false, Item.Kind: NewsKind.Security };
    public bool IsWarn => _entry.Notice is { Resolved: false, Item.Kind: NewsKind.Incident };
    public bool IsTip => _entry.Notice is { Item.Kind: NewsKind.Tip };
    public bool IsResolved => _entry.Notice is { Resolved: true };
    public bool HasInstalledTag => _entry.Tag == NewsTag.Installed;
    public bool IsNewVersion => _entry.Tag == NewsTag.New;

    /// <summary>Whether it is the entry being read: the row takes the accent bar.</summary>
    [ObservableProperty]
    private bool _isSelected;

    // The tag takes the colour of what the entry is: green for what is new or ended, blue for a
    // correction or a tip, red for security, amber for what is going on.
    public bool TagOk => IsFeat || IsResolved;
    public bool TagInfo => IsFix || IsTip;

    /// <summary>A small dot for what has not been read (and for what came with this update) until it is selected.</summary>
    [ObservableProperty]
    private bool _showDot;

    // ---- who it is for ----

    public bool IsForYou => _entry.IsForYou;

    /// <summary>"Affects your servers: Survival, Creative".</summary>
    public string AffectsText => Localizer.Format("News_AffectsFmt", string.Join(", ", _entry.Affected.Select(a => a.Name)));

    // ---- the article ----

    public string Summary => _entry switch
    {
        { Note: { } note } => note.Summary.Current,
        _ => string.Empty,
    };

    public bool HasSummary => Summary.Length > 0;

    public IReadOnlyList<string> Areas =>
        _entry.Note?.Areas.Select(a => Localizer.Get("News_Area_" + a)).ToList() ?? [];

    public IReadOnlyList<NewsSectionViewModel> Sections { get; } = [];

    public bool HasSteps => Steps.Count > 0;
    public string StepsTitle => _entry.Note?.Steps?.Title.Current ?? string.Empty;
    public IReadOnlyList<NewsStepViewModel> Steps { get; } = [];

    public bool HasCallout => _entry.Note?.Callout is not null;
    public bool CalloutIsImportant => _entry.Note?.Callout?.Kind == ReleaseCalloutKind.Important;
    public string CalloutLabel => Localizer.Get(CalloutIsImportant ? "News_CalloutImportant" : "News_CalloutNote");
    public string CalloutText => _entry.Note?.Callout?.Text.Current ?? string.Empty;

    public IReadOnlyList<NewsMediaViewModel> Media { get; } = [];
    public bool HasMedia => Media.Count > 0;

    // ---- the technical part ----

    public IReadOnlyList<NewsChangeViewModel> Changes { get; } = [];
    public IReadOnlyList<NewsPullRequestViewModel> PullRequests { get; } = [];

    /// <summary>Whether the article has a Technical tab: a release with nothing to say about the code has only the summary.</summary>
    public bool HasTechnical => Changes.Count > 0;

    public bool HasPullRequests => PullRequests.Count > 0;

    // ---- the older kinds ----

    /// <summary>The plain text of a release written before the articles. Looked up only for the selected one.</summary>
    public string LegacyText => _entry.IsLegacy ? _entry.Release!.Value.Notes : string.Empty;

    public bool IsLegacy => _entry.IsLegacy;

    public string NoticeBody => _entry.Notice?.Text.Body ?? string.Empty;
    public bool HasNoticeBody => NoticeBody.Length > 0;
    public bool HasLink => _entry.Notice?.Item.Link is not null;

    /// <summary>The status of a notice that ended: "Resolved".</summary>
    public string StatusText => IsResolved ? Localizer.Get("News_StatusResolved") : string.Empty;

    /// <summary>Opens the notice's own page in the browser.</summary>
    [RelayCommand]
    private void OpenLink() => _openLink(_entry.Notice?.Item.Link);
}

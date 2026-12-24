using System.Globalization;
using System.IO;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Imaging;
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

/// <summary>A piece of text with the picture that goes beside it, in the side-by-side layout.</summary>
public sealed record NewsSideRowViewModel(string Heading, string Body, NewsMediaViewModel Media, bool PictureLeft)
{
    public bool HasHeading => Heading.Length > 0;
}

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
public sealed partial class NewsMediaViewModel : ObservableObject, Controls.IGalleryItem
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

    /// <summary>A comparison takes a whole row of the gallery: it needs the width to be read.</summary>
    public bool FullRow => IsCompare;

    public Avalonia.Size PictureSize => First?.Size ?? default;

    /// <summary>The width the picture was made at; it is never drawn larger than that.</summary>
    public double NaturalWidth => First?.Size.Width ?? double.NaN;

    /// <summary>The widest its frame gets: the picture's own width, or less if that would make it too tall.</summary>
    public double FrameWidth => First is { Size: { Width: > 0, Height: > 0 } size }
        ? Math.Min(size.Width, Controls.GalleryPanel.MaxPictureHeight * size.Width / size.Height)
        : double.PositiveInfinity;

    /// <summary>Whether it is the one shown large, in the layout with thumbnails.</summary>
    [ObservableProperty]
    private bool _isShown;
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

/// <summary>A small coloured label: what kind of thing a note or a notice is.</summary>
public sealed record NewsTagViewModel(string Text, bool IsOk, bool IsInfo, bool IsWarn, bool IsDanger, bool IsPlain);

/// <summary>One note of a release, shown inside the article of the release.</summary>
public sealed partial class NewsNoteViewModel : ObservableObject
{
    private readonly NoteFit _fit;

    public NewsNoteViewModel(NoteFit fit, Version version, bool showTitle, Action<string?> openLink)
    {
        _fit = fit;
        var note = fit.Note;
        ShowTitle = showTitle;
        Tag = NewsEntryViewModel.TagOf(note.Kind);
        Sections = note.Sections.Select(s => new NewsSectionViewModel(s.Heading.Current, s.Body.Current)).ToList();
        Steps = note.Steps?.Items.Select((t, i) => new NewsStepViewModel(i + 1, t.Current)).ToList() ?? [];
        Changes = note.Changes.Select(c => new NewsChangeViewModel(c, version, openLink)).ToList();
        PullRequests = note.Prs.Select(n => new NewsPullRequestViewModel(n, openLink)).ToList();
        Media = note.Media.Select(m => new NewsMediaViewModel(m, version)).ToList();

        IsShowcase = note.MediaLayout == ReleaseMediaLayout.Showcase && Media.Count > 1;
        if (IsShowcase) Show(Media[0]);

        // Side by side: the summary and then each section get a picture, in order, while there are
        // both. A comparison is left out of it, as it needs the whole width.
        var sideRows = new List<NewsSideRowViewModel>();
        if (note.MediaLayout == ReleaseMediaLayout.Side)
        {
            var texts = new[] { new NewsSectionViewModel(string.Empty, Summary) }.Concat(Sections);
            var pictures = Media.Where(m => !m.IsCompare);
            sideRows = texts.Zip(pictures)
                .Select((pair, i) => new NewsSideRowViewModel(pair.First.Heading, pair.First.Body, pair.Second, i % 2 == 1))
                .ToList();
        }
        SideRows = sideRows;
    }

    /// <summary>The rows of the side-by-side layout; empty for the other two.</summary>
    public IReadOnlyList<NewsSideRowViewModel> SideRows { get; }
    public bool IsSide => SideRows.Count > 0;

    /// <summary>Whether the summary stands on its own, and not beside a picture.</summary>
    public bool ShowSummary => !IsSide;

    /// <summary>The sections that are not beside a picture.</summary>
    public IReadOnlyList<NewsSectionViewModel> PlainSections => IsSide ? Sections.Skip(SideRows.Count - 1).ToList() : Sections;

    /// <summary>The pictures shown as a gallery: all of them, or the ones the side layout did not take.</summary>
    public IReadOnlyList<NewsMediaViewModel> GalleryMedia => IsShowcase ? [] : Media.Except(SideRows.Select(r => r.Media)).ToList();
    public bool HasGallery => GalleryMedia.Count > 0;

    public bool IsShowcase { get; }

    /// <summary>The picture shown large above the thumbnails.</summary>
    [ObservableProperty]
    private NewsMediaViewModel? _shownMedia;

    [RelayCommand]
    private void Show(NewsMediaViewModel media)
    {
        foreach (var each in Media) each.IsShown = ReferenceEquals(each, media);
        ShownMedia = media;
    }

    public NewsTagViewModel Tag { get; }

    /// <summary>Whether to put its title over it: a release of a single note already has that title.</summary>
    public bool ShowTitle { get; }

    public string Title => _fit.Note.Title.Current;
    public string Summary => _fit.Note.Summary.Current;

    /// <summary>"Bedrock · Network · Playit": the parts of the app this change touches.</summary>
    public string AreasText => string.Join(" · ", _fit.Note.Areas.Select(a => Localizer.Get("News_Area_" + a)));
    public bool HasAreas => _fit.Note.Areas.Count > 0;
    public bool IsForYou => _fit.IsForYou;
    public string AffectsText => Localizer.Format("News_AffectsFmt", string.Join(", ", _fit.Affected.Select(a => a.Name)));

    public IReadOnlyList<NewsSectionViewModel> Sections { get; }
    public bool HasSteps => Steps.Count > 0;
    public string StepsTitle => _fit.Note.Steps?.Title.Current ?? string.Empty;
    public IReadOnlyList<NewsStepViewModel> Steps { get; }

    public bool HasCallout => _fit.Note.Callout is not null;
    public string CalloutLabel => Localizer.Get(_fit.Note.Callout?.Kind == ReleaseCalloutKind.Important ? "News_CalloutImportant" : "News_CalloutNote");
    public string CalloutText => _fit.Note.Callout?.Text.Current ?? string.Empty;

    public IReadOnlyList<NewsMediaViewModel> Media { get; }
    public bool HasMedia => Media.Count > 0;

    public IReadOnlyList<NewsChangeViewModel> Changes { get; }
    public IReadOnlyList<NewsPullRequestViewModel> PullRequests { get; }
    public bool HasChanges => Changes.Count > 0;
    public bool HasPullRequests => PullRequests.Count > 0;
}

/// <summary>
/// One entry of the News list and, when selected, the article beside it: a notice, a release with
/// everything it brought, or a release that only has plain text.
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

        if (entry.Release is { } release)
        {
            var several = entry.Notes.Count > 1;
            Notes = entry.Notes.Select(n => new NewsNoteViewModel(n, release.Version, several, openLink)).ToList();
        }

        Tags = BuildTags();
    }

    public NewsEntry Entry => _entry;
    public string Key => _entry.Key;

    // ---- the list row ----

    public string Title
    {
        get
        {
            if (_entry.Notice is { } notice) return notice.Text.Title;
            var release = _entry.Release!.Value;
            if (release.Structured is { } notes)
            {
                if (notes.Headline is { } headline) return headline.Current;
                if (notes.Notes.Count == 1) return notes.Notes[0].Title.Current;
            }
            return Localizer.Format("News_VersionFmt", release.Label);
        }
    }

    /// <summary>"1.23.4 · 4 Dec 2026", or the date of a notice.</summary>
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

    /// <summary>The version of a release, which the list shows in its own colour: "1.23.4". Empty for a notice.</summary>
    public string VersionLabel => _entry.Release?.Label ?? string.Empty;

    /// <summary>What follows the version in the list: " · 4 Dec 2026", or the date of a notice.</summary>
    public string DateText => _entry.Notice is not null ? Meta
        : _entry.Release!.Value.Structured is { } notes
            ? " · " + notes.Date.ToString("d MMM yyyy", CultureInfo.CurrentUICulture)
            : string.Empty;

    /// <summary>Whether it is a notice of the signed file, which the list keeps apart from the versions.</summary>
    public bool IsNotice => _entry.Notice is not null;

    /// <summary>The kinds of thing it holds, each once: a release with new things and fixes carries both.</summary>
    public IReadOnlyList<NewsTagViewModel> Tags { get; }

    internal static NewsTagViewModel TagOf(ReleaseNoteKind kind) => kind switch
    {
        ReleaseNoteKind.Feature => new(Localizer.Get("News_KindFeature"), true, false, false, false, false),
        ReleaseNoteKind.Improvement => new(Localizer.Get("News_KindImprovement"), true, false, false, false, false),
        ReleaseNoteKind.Fix => new(Localizer.Get("News_KindFix"), false, true, false, false, false),
        _ => new(Localizer.Get("News_KindSecurity"), false, false, false, true, false),
    };

    private IReadOnlyList<NewsTagViewModel> BuildTags()
    {
        if (_entry.Notice is { } notice)
            return
            [
                notice.Item.Kind switch
                {
                    NewsKind.Incident => new(Localizer.Get("News_KindIncident"), notice.Resolved, false, !notice.Resolved, false, false),
                    NewsKind.Security => new(Localizer.Get("News_KindSecurity"), notice.Resolved, false, false, !notice.Resolved, false),
                    _ => new NewsTagViewModel(Localizer.Get("News_KindTip"), false, true, false, false, false),
                },
            ];

        if (_entry.IsLegacy)
            return [new(Localizer.Get("News_KindVersion"), false, false, false, false, true)];

        // Security first, then new things, then fixes: what matters most reads first.
        return _entry.Notes.Select(n => n.Note.Kind)
            .OrderBy(k => k switch { ReleaseNoteKind.Security => 0, ReleaseNoteKind.Feature => 1, ReleaseNoteKind.Improvement => 2, _ => 3 })
            .Select(TagOf).DistinctBy(t => t.Text).ToList();
    }

    // The band behind the article takes the colour of what matters most in it.
    public bool IsSec => _entry.Notice is { Resolved: false, Item.Kind: NewsKind.Security } || _entry.Notes.Any(n => n.Note.Kind == ReleaseNoteKind.Security);
    public bool IsWarn => _entry.Notice is { Resolved: false, Item.Kind: NewsKind.Incident };
    public bool IsFeat => !IsSec && _entry.Notes.Any(n => n.Note.Kind is ReleaseNoteKind.Feature or ReleaseNoteKind.Improvement);
    public bool IsFix => !IsSec && !IsFeat && _entry.Notes.Any(n => n.Note.Kind == ReleaseNoteKind.Fix);
    public bool IsTip => _entry.Notice is { Item.Kind: NewsKind.Tip };
    public bool IsResolved => _entry.Notice is { Resolved: true };
    public bool HasInstalledTag => _entry.Tag == NewsTag.Installed;
    public bool IsNewVersion => _entry.Tag == NewsTag.New;

    /// <summary>Whether it is the entry being read: the row takes the block.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>A small dot for what has not been read (and for what came with this update) until it is selected.</summary>
    [ObservableProperty]
    private bool _showDot;

    // ---- who it is for ----

    public bool IsForYou => _entry.IsForYou;

    /// <summary>"Affects your servers: Survival, Creative".</summary>
    public string AffectsText => Localizer.Format("News_AffectsFmt", string.Join(", ", _entry.Affected.Select(a => a.Name)));

    // ---- the article ----


    /// <summary>One block for each thing the release brought.</summary>
    public IReadOnlyList<NewsNoteViewModel> Notes { get; } = [];
    public bool HasNotes => Notes.Count > 0;

    // ---- the technical part ----

    /// <summary>The notes that have something to say about the code.</summary>
    public IReadOnlyList<NewsNoteViewModel> TechnicalNotes => Notes.Where(n => n.HasChanges).ToList();

    /// <summary>Whether the article has a Technical tab: a release with nothing to say about the code has only the summary.</summary>
    public bool HasTechnical => Notes.Any(n => n.HasChanges);

    // ---- the older kinds ----

    /// <summary>The plain text of a release written before the articles. Looked up only for the selected one.</summary>
    public string LegacyText => _entry.IsLegacy ? _entry.Release!.Value.Notes : string.Empty;

    public bool IsLegacy => _entry.IsLegacy;

    public string NoticeBody => _entry.Notice?.Text.Body ?? string.Empty;
    public bool HasNoticeBody => NoticeBody.Length > 0;
    public bool HasLink => _entry.Notice?.Item.Link is not null;

    /// <summary>The words of the notice's button: "Join the Discord" for one that names Discord.</summary>
    public string LinkText => Localizer.Get(IsDiscord ? "News_JoinDiscord" : "News_MoreInfo");

    /// <summary>A brand's button wears the brand; any other is a plain button.</summary>
    public bool IsBrandLink => IsDiscord;

    // ---- how a notice looks: its picture beside the title, or across the top ----

    /// <summary>Opens with a band across the top instead of the square beside the title.</summary>
    public bool IsBanner => _entry.Notice?.Item.Style == NewsStyle.Banner;

    /// <summary>The square with its picture: every notice in the list, and the article of one without a band.</summary>
    public bool ShowBadge => IsNotice && !IsBanner;

    public bool IsDiscord => _entry.Notice?.Item.Brand == NewsBrand.Discord;

    // Which picture: the brand's, or else the kind's. One of the four is true for every notice.
    public bool GlyphDiscord => IsDiscord;
    public bool GlyphTip => IsNotice && !IsDiscord && _entry.Notice!.Item.Kind == NewsKind.Tip;
    public bool GlyphIncident => IsNotice && !IsDiscord && _entry.Notice!.Item.Kind == NewsKind.Incident;
    public bool GlyphSecurity => IsNotice && !IsDiscord && _entry.Notice!.Item.Kind == NewsKind.Security;

    /// <summary>The status of a notice that ended: "Resolved".</summary>
    public string StatusText => IsResolved ? Localizer.Get("News_StatusResolved") : string.Empty;

    /// <summary>Opens the notice's own page in the browser.</summary>
    [RelayCommand]
    private void OpenLink() => _openLink(_entry.Notice?.Item.Link);
}

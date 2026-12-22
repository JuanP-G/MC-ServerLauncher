using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models.Modrinth;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>One published version, with the button that installs exactly that one.</summary>
public partial class ModVersionViewModel : ObservableObject
{
    private readonly ModDetailsViewModel _parent;
    private readonly VersionResult _version;

    public string Name { get; }

    public string VersionNumber => _version.VersionNumber;

    /// <summary>Release, beta or alpha in the user's language, shown as a coloured chip.</summary>
    public string TypeText { get; }

    public IBrush TypeBrush { get; }

    public string DateText { get; }

    public string DownloadsText { get; }

    public string SizeText { get; }

    [ObservableProperty]
    private bool _isInstalling;

    private static readonly IBrush ReleaseBrush =
        new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultSuccess));
    private static readonly IBrush BetaBrush =
        new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultWarning));
    private static readonly IBrush AlphaBrush =
        new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultError));

    public ModVersionViewModel(ModDetailsViewModel parent, VersionResult version)
    {
        _parent = parent;
        _version = version;

        Name = string.IsNullOrWhiteSpace(version.Name) ? version.VersionNumber : version.Name!;
        var type = (version.VersionType ?? "release").ToLowerInvariant();
        TypeText = type switch
        {
            "release" => Localizer.Get("Store_VersionRelease"),
            "beta" => Localizer.Get("Store_VersionBeta"),
            "alpha" => Localizer.Get("Store_VersionAlpha"),
            _ => type
        };
        TypeBrush = type switch
        {
            "beta" => BetaBrush,
            "alpha" => AlphaBrush,
            _ => ReleaseBrush
        };
        DateText = ModDetailsViewModel.FormatDate(version.DatePublished);
        DownloadsText = ModDetailsViewModel.FormatCount(version.Downloads);

        var primary = version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault();
        SizeText = primary is { Size: > 0 } ? ByteSize.Format(primary.Size) : string.Empty;
    }

    public bool HasSize => !string.IsNullOrEmpty(SizeText);

    [RelayCommand]
    private async Task Install()
    {
        IsInstalling = true;
        try { await _parent.InstallVersionAsync(_version); }
        finally { IsInstalling = false; }
    }
}

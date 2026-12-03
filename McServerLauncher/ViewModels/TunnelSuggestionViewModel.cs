using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>One line of the "things I can fix" panel: what is wrong, and the button that fixes it.</summary>
public sealed partial class TunnelSuggestionViewModel
{
    private readonly TunnelsViewModel _owner;
    private readonly TunnelSuggestion _suggestion;

    public TunnelSuggestionViewModel(TunnelsViewModel owner, TunnelSuggestion suggestion,
        bool canFixHere = true)
    {
        _owner = owner;
        _suggestion = suggestion;
        CanFixHere = canFixHere;
    }

    /// <summary>
    /// False when the only key that can see the tunnel is read-only: the fix is then made on playit.gg.
    /// </summary>
    public bool CanFixHere { get; }

    public bool IsProblem => _suggestion.IsProblem;

    public string Text => _suggestion.Kind switch
    {
        TunnelSuggestionKind.DeleteOrphan =>
            Localizer.Format("Tun_Fix_OrphanFmt", _suggestion.Subject),
        TunnelSuggestionKind.DeleteDuplicate =>
            Localizer.Format("Tun_Fix_DuplicateFmt", _suggestion.Subject, _suggestion.Other),
        TunnelSuggestionKind.SharedPort =>
            Localizer.Format("Tun_Fix_SharedFmt", _suggestion.Other, _suggestion.Subject),
        TunnelSuggestionKind.DeleteLegacyBedrock =>
            Localizer.Format("Tun_Fix_LegacyBedrockFmt", _suggestion.Subject, _suggestion.Other),
        TunnelSuggestionKind.CreateJava =>
            Localizer.Format("Tun_Fix_CreateJavaFmt", _suggestion.Subject, _suggestion.Port),
        _ => Localizer.Format("Tun_Fix_CreateBedrockFmt", _suggestion.Subject, _suggestion.Port),
    };

    public string ButtonText => !CanFixHere ? Localizer.Get("Tun_Fix_OnWeb") : _suggestion.Kind switch
    {
        TunnelSuggestionKind.DeleteOrphan or TunnelSuggestionKind.DeleteDuplicate
            or TunnelSuggestionKind.DeleteLegacyBedrock
            => Localizer.Get("Tun_Fix_Delete"),
        // A shared Bedrock port is not in the server's properties, so "change the port" has nothing to
        // open: the app moves it to a free one itself.
        TunnelSuggestionKind.SharedPort when _suggestion.Udp =>
            Localizer.Format("Tun_Fix_MoveBedrockFmt", _suggestion.Subject),
        TunnelSuggestionKind.SharedPort => Localizer.Format("Tun_Fix_ChangePortFmt",
            _suggestion.Subject),
        TunnelSuggestionKind.CreateJava => Localizer.Get("Tun_Fix_Create"),
        _ => Localizer.Get("Tun_Fix_CreateBedrock"),
    };

    [RelayCommand]
    private Task Apply()
    {
        if (CanFixHere) return _owner.ApplyAsync(_suggestion);
        _owner.OpenWebForChange();
        return Task.CompletedTask;
    }
}

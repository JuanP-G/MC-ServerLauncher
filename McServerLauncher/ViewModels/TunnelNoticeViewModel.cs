using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>One of Playit's messages on the account card.</summary>
public partial class TunnelNoticeViewModel(PlayitApiService.PlayitNotice notice)
{
    public string Message => notice.Message;
    public bool HasLink => notice.Link is not null;

    [RelayCommand]
    private void Open()
    {
        if (notice.Link is { } link) BrowserLauncher.Open(link);
    }
}

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>The players' pack of one server, as the Mods tab lists it.</summary>
public sealed partial class PlayerPackViewModel : ObservableObject
{
    private readonly ServerConfig _config;
    private readonly InstallNoticeViewModel _notice;

    public PlayerPackViewModel(ServerConfig config, InstallNoticeViewModel notice)
    {
        _config = config;
        _notice = notice;
    }

    /// <summary>
    /// The client-only mods added for this server's players: Sodium, MaLiLib, a minimap. The server
    /// never loads them (see <see cref="ClientPack"/>); the export puts them in the pack.
    /// </summary>
    public ObservableCollection<ModItem> ClientPackMods { get; } = new();

    public bool HasClientPack => ClientPackMods.Count > 0;

    /// <summary>"Players' pack (3)".</summary>
    public string ClientPackTitleText => Localizer.Format("PlayerPack_TitleFmt",
        ClientPackMods.Count);

    internal void Refresh()
    {
        ClientPackMods.Clear();
        if (!ServerTypeCatalog.IsPluginBased(_config.Type))
            foreach (var file in ClientPack.Jars(_config))
                ClientPackMods.Add(new ModItem(file, Path.GetFileName(file), isEnabled: true));

        OnPropertyChanged(nameof(HasClientPack));
        OnPropertyChanged(nameof(ClientPackTitleText));
    }

    /// <summary>
    /// Takes a jar out of the pack. Not asked first, unlike deleting from the server: it is a copy of
    /// something the store has, and adding it back is one click.
    /// </summary>
    [RelayCommand]
    private void RemoveFromClientPack(ModItem? mod)
    {
        if (mod is null) return;
        try { File.Delete(mod.FilePath); }
        catch (Exception ex)
        {
            _notice.Show(Localizer.Format("Msg_ModDeleteError", ErrorMessages.Describe(ex)),
                failed: true);
        }
        Refresh();
    }
}

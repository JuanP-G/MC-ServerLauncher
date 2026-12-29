using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>The page of ways to make a struggling server cope, which takes the place of the tabs.</summary>
public partial class ServerViewModel
{
    // --- The solutions page ---

    /// <summary>The page that replaces the tabs, or null while the tabs show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowingSolutions), nameof(ShowingTabs))]
    private PerformanceSolutionsViewModel? _solutions;

    public bool ShowingSolutions => Solutions is not null;
    public bool ShowingTabs => Solutions is null && !Invite.IsOpen;

    [RelayCommand]
    private void ShowPerformanceSolutions()
    {
        Invite.CloseCommand.Execute(null);
        Solutions?.Dispose();
        Solutions = new PerformanceSolutionsViewModel(this, Resources.Evaluate());
    }

    /// <summary>Back to the tabs.</summary>
    internal void CloseSolutions()
    {
        Solutions?.Dispose();
        Solutions = null;
    }

    /// <summary>What reads and writes this server's settings, for its settings page to use the same one.</summary>
    internal ServerPropertiesService Properties => _properties;

    internal IReadOnlyDictionary<string, string> ReadProperties() => _properties.Read(Config.PropertiesPath);

    internal Task WritePropertiesAsync(IDictionary<string, string> changes) =>
        _properties.UpdateAsync(Config.PropertiesPath, changes);
}

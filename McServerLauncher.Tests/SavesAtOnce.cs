using McServerLauncher.ViewModels;
using McServerLauncher.Views;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Tests;

/// <summary>Saving the settings of a server that is not Horizon's, which ends before it returns.</summary>
/// <remarks>
/// Only Horizon's settings are written by another program and waited for; <see cref="HorizonSlowSaveTests"/>
/// has those. The check is part of every test that saves: one that did not end at once would be read
/// before it was written.
/// </remarks>
internal static class SavesAtOnce
{
    public static bool Save(this ServerSettingsView view) => Ended(view.SaveAsync());

    public static ServerSettingsSaved Apply(this ServerSettingsDraft draft) => Ended(draft.ApplyAsync());

    private static T Ended<T>(Task<T> save)
    {
        Assert.True(save.IsCompleted, "the save did not end at once");
        return save.GetAwaiter().GetResult();
    }
}

using McServerLauncher.Localization;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.ViewModels;

/// <summary>What a server just made, or a folder just taken over, still needs once it is on the list.</summary>
internal static class NewServerSetup
{
    /// <summary>Does the extras that were ticked and starts the server if that was asked for.</summary>
    /// <param name="vm">The server, already registered and saved.</param>
    /// <param name="result">What the new-server panel was asked for.</param>
    /// <param name="ensurePlayitAgent">The Playit key, asking the user to connect if there is none.</param>
    /// <param name="save">Writes the server list, after a step changed the server's config.</param>
    internal static async Task RunAsync(ServerViewModel vm, NewServerResult result,
        Func<Task<string?>> ensurePlayitAgent, Action save)
    {
        // The same steps for a folder that was taken over as for a server just made: the options
        // the panel showed apply to both. Each one on its own: one that fails says so in the
        // server's console and the others still run (see SetUpStepAsync).
        // Create the Playit tunnel (errors are visible in the server's console).
        string? playitKey = null;
        if (result.CreateTunnel)
        {
            await SetUpStepAsync(vm, async () =>
            {
                playitKey = await ensurePlayitAgent();
                if (playitKey is not null)
                    await vm.Tunnel.CreateTunnelAsync(playitKey);
            });
        }

        // Crossplay after the Java tunnel, not before: setting it up needs the Playit key that
        // step obtains, and the Bedrock tunnel is a second one alongside the Java one.
        if (result.Config.CrossplayEnabled)
        {
            await SetUpStepAsync(vm, () => vm.Crossplay.SetUpCrossplayAsync(playitKey));
            save();
        }

        if (result.Config.MultiVersionEnabled)
        {
            await SetUpStepAsync(vm, vm.Crossplay.SetUpMultiVersionAsync);
            save();
        }

        if (result.Config.BedrockModContentEnabled)
        {
            await SetUpStepAsync(vm, vm.Crossplay.SetUpBedrockModContentAsync);
            save();
        }

        // First launch to generate the world and files.
        // Execute does not ask CanExecute, and the steps above can wait for an answer: meanwhile the user may
        // have started it with the button, and a second start would back it up and fail on top of the first.
        if (result.AutoStart && vm.CanStart)
            vm.StartCommand.Execute(null);
    }

    /// <summary>
    /// Runs one setup step of a new server; a failure is said in its console instead of ending the rest.
    /// </summary>
    /// <remarks>
    /// The steps ran one after another inside a task nobody awaited, so the first that threw
    /// skipped every later one, the first start included, and nothing said so: crossplay failing
    /// left multi-version unset and the server unstarted, with a quiet console.
    /// </remarks>
    internal static async Task SetUpStepAsync(ServerViewModel server, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            server.SayInConsole(Localizer.Format("Msg_NewServerStepFailedFmt", ErrorMessages.Describe(ex)));
        }
    }
}

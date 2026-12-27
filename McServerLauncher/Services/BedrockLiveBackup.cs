using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Backs up the world of a Bedrock server that is running, the way Mojang's guide says to.
/// </summary>
/// <remarks>
/// <code>
/// save hold
/// save query      (again and again, until it lists the files)
/// zip exactly those files, each cut at the length it gave
/// save resume
/// </code>
/// <para>
/// Not <see cref="LiveWorldBackup"/> with other words: a Java server is asked to finish writing and then
/// left alone, while this one goes on appending to its database and says how much of each file belongs to
/// the copy. Without that list there is nothing safe to copy, so where the other copies anyway and says
/// so, this gives up. <c>save resume</c> is sent whatever happens, for the same reason as
/// <c>save-on</c> there.
/// </para>
/// </remarks>
internal static class BedrockLiveBackup
{
    /// <summary>How many times the server is asked before giving up: about a minute.</summary>
    internal const int MaxQuestions = 60;

    private static readonly TimeSpan BetweenQuestions = TimeSpan.FromSeconds(1);

    /// <summary>Runs the sequence above and returns the new zip's path, or null if there was nothing to copy.</summary>
    /// <param name="service">Does the zipping and the pruning.</param>
    /// <param name="config">The server whose world is being copied.</param>
    /// <param name="trigger">Why this backup is being made; it ends up in the file's name.</param>
    /// <param name="sendCommand">Writes a line to the server's console.</param>
    /// <param name="waitForFiles">
    /// Starts listening for the list and returns the wait, null when it did not come in time. Called
    /// before each question is sent, so an answer that comes at once is not missed.
    /// </param>
    /// <param name="log">Where the steps are reported.</param>
    /// <param name="ct">Cancels the copy. <c>save resume</c> is still sent.</param>
    /// <exception cref="UserFacingException">The server never said its files were ready.</exception>
    internal static async Task<string?> RunAsync(WorldBackupService service, ServerConfig config, string trigger,
        Action<string> sendCommand, Func<TimeSpan, Task<IReadOnlyList<BedrockSavedFile>?>> waitForFiles,
        IProgress<string>? log, CancellationToken ct)
    {
        log?.Report(Localizer.Get("Msg_BackupPausingSaves"));
        sendCommand("save hold");
        try
        {
            var files = await AskForFilesAsync(sendCommand, waitForFiles)
                ?? throw new UserFacingException(Localizer.Get("Msg_BedrockBackupNotReady"));

            var zip = await service.CreateHeldBackupAsync(config, trigger, files, log, ct);
            // The files on disk are already ahead of the copy: it must never pass for the world as it is.
            if (zip is not null) service.ForgetLastBackup(config);
            return zip;
        }
        finally
        {
            sendCommand("save resume");
            log?.Report(Localizer.Get("Msg_BackupSavesResumed"));
        }
    }

    private static async Task<IReadOnlyList<BedrockSavedFile>?> AskForFilesAsync(Action<string> sendCommand,
        Func<TimeSpan, Task<IReadOnlyList<BedrockSavedFile>?>> waitForFiles)
    {
        for (var question = 0; question < MaxQuestions; question++)
        {
            var answer = waitForFiles(BetweenQuestions);
            sendCommand("save query");
            if (await answer is { } files) return files;
        }
        return null;
    }
}

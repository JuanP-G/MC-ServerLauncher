namespace McServerLauncher.Services;

/// <summary>Moves and deletes files that something else can be holding for a moment.</summary>
/// <remarks>
/// On Windows a folder cannot be renamed while any program has a file of it open, and an antivirus or
/// the search index opens what has just been written. Seen with a real Bedrock server: the 3,500 files
/// of an update went in, and renaming the folder with the old ones was refused.
/// </remarks>
internal static class Patiently
{
    /// <summary>How long it is tried for.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Does <paramref name="work"/>, again while it is refused, for up to <see cref="Limit"/>. What the
    /// last try threw is thrown. Blocks: not for the UI thread.
    /// </summary>
    internal static void Do(Action work)
    {
        var until = DateTime.UtcNow + Limit;
        while (true)
        {
            try
            {
                work();
                return;
            }
            // Something that is not there will not be there in a moment either.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       && ex is not (FileNotFoundException or DirectoryNotFoundException)
                                       && DateTime.UtcNow < until)
            {
                Thread.Sleep(Pause);
            }
        }
    }
}

using Avalonia.Media.Imaging;
using McServerLauncher.Services;

namespace McServerLauncher.Imaging;

/// <summary>The face on a player's skin, by name.</summary>
/// <remarks>
/// One address for the list and the profile, so a face is fetched once and both find it in the cache.
/// Asking for it tells mc-heads.net the name, which is why nothing asks until the face is to be drawn.
/// </remarks>
public static class PlayerHeads
{
    /// <summary>How many are fetched at once. A server knows hundreds of players; its page is not worth a burst.</summary>
    private static readonly SemaphoreSlim Turn = new(4);

    /// <summary>Where the pictures come from. Replaced once by the tests, which must not reach the network.</summary>
    internal static Func<string, Task<Bitmap?>> Source { get; set; } = url => ImageCache.GetAsync(url);

    /// <summary>Where a skin comes from, as the bytes of its file. Replaced once by the tests too.</summary>
    internal static Func<string, Task<byte[]?>> SkinSource { get; set; } = url => ImageCache.GetBytesAsync(url);

    /// <summary>The address of a face, or null for a name no Java account can have.</summary>
    /// <remarks>A Bedrock player's (".Steve") is not asked for: it would come back as some other person's.</remarks>
    internal static string? UrlOf(string name) =>
        PlayerNames.IsValid(name) ? $"https://mc-heads.net/avatar/{Uri.EscapeDataString(name)}/64" : null;

    /// <summary>The two whose face mc-heads.net gives upside down, as the game shows them.</summary>
    private static bool IsUpsideDown(string name) =>
        name.Equals("Dinnerbone", StringComparison.OrdinalIgnoreCase) || name.Equals("Grumm", StringComparison.OrdinalIgnoreCase);

    /// <summary>The face, or null when there is none to show.</summary>
    public static async Task<Bitmap?> GetAsync(string name)
    {
        if (UrlOf(name) is not { } url) return null;
        await Turn.WaitAsync();
        try
        {
            // A face says nothing of which way up it is; the skin does, so theirs is cut out of it.
            if (!IsUpsideDown(name)) return await Source(url);
            return await SkinSource(SkinUrlOf(name)) is { } skin ? await Task.Run(() => PlayerBust.FaceFrom(skin)) : null;
        }
        finally { Turn.Release(); }
    }

    private static string SkinUrlOf(string name) => $"https://mc-heads.net/skin/{Uri.EscapeDataString(name)}";

    /// <summary>The player from the waist up, or null when there is no skin to draw.</summary>
    public static async Task<Bitmap?> BustAsync(string name)
    {
        if (!PlayerNames.IsValid(name)) return null;
        return await SkinSource(SkinUrlOf(name)) is { } skin
            ? await Task.Run(() => PlayerBust.From(skin)) : null;
    }
}

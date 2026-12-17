using System.Text.RegularExpressions;

namespace McServerLauncher.Services;

/// <summary>
/// Which of the lines Horizon writes on standard error are only telling how the start is going.
/// </summary>
/// <remarks>
/// <para>
/// The console paints standard error red, which is right for a Java server. Horizon also reports
/// its loading steps there, so every healthy start looked like a failing one.
/// </para>
/// <para>
/// A closed list on purpose: a line that is not on it stays red, so a panic, or a message a newer
/// build adds, is never hidden. Taken from nightly-2026-12-06.
/// </para>
/// </remarks>
public static partial class HorizonConsole
{
    /// <summary>Whether this line of standard error is an ordinary notice.</summary>
    public static bool IsNotice(string line) => Notice().IsMatch(line);

    [GeneratedRegex(@"^(" +
                    @"Horizon Nightly \d{4}-\d{2}-\d{2}\b" +
                    @"|Horizon: (ignoring .+: no such vanilla particle in this version" +
                    @"|resources loaded in |control socket |worldgen data loaded in |live features ready in )" +
                    @"|load [a-z ]+: \d+(\.\d+)?m?s$" +
                    @"|\[lan\] listening on " +
                    @"|\[horizon\] force-stop-v\d+$" +
                    @")")]
    private static partial Regex Notice();
}

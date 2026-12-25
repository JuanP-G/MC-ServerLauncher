using System.Diagnostics;
using System.Runtime.Versioning;
using McServerLauncher.Localization;
using Microsoft.Win32;

namespace McServerLauncher.Services;

/// <summary>What an invitation can be sent with.</summary>
public enum InviteChannel
{
    WhatsApp,
    Discord,
    Telegram,
    Mail
}

/// <summary>
/// Opens a messaging app with the invitation written in it, for the user to choose who gets it.
/// </summary>
/// <remarks>
/// <para>
/// Nothing is ever sent from here: each app shows the message and waits for its own Send. None of them
/// takes a file from a link, which is why the mods go through the clipboard.
/// </para>
/// <para>
/// Kept apart from <see cref="BrowserLauncher"/>, which opens links that other people wrote and so
/// refuses everything that is not a web page. Here the scheme is one of four written below, and all
/// that varies is the text, always escaped.
/// </para>
/// </remarks>
public sealed class InviteSender
{
    /// <summary>Whether this computer has an app for a scheme. A test answers for itself.</summary>
    internal Func<string, bool> HasApp { get; init; } = IsRegistered;

    /// <summary>Hands an address to the system; false when it could not. A test keeps it instead.</summary>
    internal Func<string, bool> Launch { get; init; } = Start;

    /// <summary>
    /// Whether the channel opens with the message already written. Discord has no link that does, so
    /// there it has to be pasted.
    /// </summary>
    public static bool TakesText(InviteChannel channel) => channel != InviteChannel.Discord;

    /// <summary>Opens <paramref name="channel"/>: its app when it is installed, its web page otherwise.</summary>
    /// <param name="channel">What to open.</param>
    /// <param name="invitation">What it says.</param>
    /// <param name="audience">Who it is for.</param>
    /// <param name="guide">The address of the page that explains how to join.</param>
    /// <returns>False when nothing could be opened.</returns>
    public bool Open(InviteChannel channel, Invitation invitation, InviteAudience audience, string guide) =>
        Launch(Address(channel, invitation, audience, guide, HasApp(Scheme(channel))));

    /// <summary>The address that opens a channel with the message in it.</summary>
    internal static string Address(InviteChannel channel, Invitation invitation, InviteAudience audience,
        string guide, bool app) => channel switch
        {
            // https://faq.whatsapp.com/5913398998672934: without a number it asks who to send it to.
            InviteChannel.WhatsApp => (app ? "whatsapp://send?text=" : "https://wa.me/?text=")
                + Uri.EscapeDataString(invitation.Message(audience, guide)),

            // https://core.telegram.org/api/links: the address goes first whatever we do, and it is required.
            InviteChannel.Telegram => (app ? "tg://msg_url?url=" : "https://t.me/share/url?url=")
                + Uri.EscapeDataString(guide) + "&text=" + Uri.EscapeDataString(invitation.Message(audience, guide: null)),

            InviteChannel.Discord => app ? "discord://-/channels/@me" : "https://discord.com/channels/@me",

            // RFC 6068: a line break in a mailto is CRLF.
            _ => "mailto:?subject=" + Uri.EscapeDataString(Localizer.Get("Invite_MsgHello"))
                + "&body=" + Uri.EscapeDataString(invitation.Message(audience, guide).ReplaceLineEndings("\r\n"))
        };

    private static string Scheme(InviteChannel channel) => channel switch
    {
        InviteChannel.WhatsApp => "whatsapp",
        InviteChannel.Telegram => "tg",
        InviteChannel.Discord => "discord",
        _ => "mailto"
    };

    /// <summary>Only Windows can be asked cheaply; elsewhere the web page does, and it offers the app.</summary>
    private static bool IsRegistered(string scheme) => OperatingSystem.IsWindows() && IsInRegistry(scheme);

    [SupportedOSPlatform("windows")]
    private static bool IsInRegistry(string scheme)
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(scheme);
            return key?.GetValue("URL Protocol") is not null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Start(string address)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo { FileName = address, UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException
                                      or FileNotFoundException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}

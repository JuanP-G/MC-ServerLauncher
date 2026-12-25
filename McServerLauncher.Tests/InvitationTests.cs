using System.Globalization;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>The message that invites a friend, and the links that open an app with it.</summary>
public class InvitationTests
{
    private const string Java = "aventura.gl.joinmc.link";
    private const string Bedrock = "aventura-bedrock.at.ply.gg";

    public static TheoryData<string> Languages => ["es", "en", "de", "fr", "pt"];

    private static readonly Invitation Full =
        new(Java, Bedrock, "41234", "26.2", "Fabric", PlayerModsNeed.Needed);

    private static T In<T>(string language, Func<T> what)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        try { return what(); }
        finally { CultureInfo.CurrentUICulture = before; }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheMessageHasWhatIsNeededToJoinAndTheGuide(string language)
    {
        var guide = AppLinks.JoinGuide(language);
        var text = In(language, () => Full.Message(InviteAudience.Anyone, guide));

        Assert.All(new[] { Java, "26.2", "Fabric", Bedrock, "41234", guide }, part => Assert.Contains(part, text));
        Assert.DoesNotContain("{", text);
        Assert.DoesNotContain("Invite_", text);
    }

    [Fact]
    public void EachFriendGetsOnlyTheirOwnAddress()
    {
        var java = Full.Message(InviteAudience.Java, "g");
        var bedrock = Full.Message(InviteAudience.Bedrock, "g");

        Assert.Contains(Java, java);
        Assert.DoesNotContain(Bedrock, java);
        Assert.Contains(Bedrock, bedrock);
        Assert.DoesNotContain(Java, bedrock);
        // Mods cannot be installed there, so nobody is told to.
        Assert.DoesNotContain("zip", bedrock);
    }

    [Theory]
    [InlineData(InviteAudience.Anyone)]
    [InlineData(InviteAudience.Bedrock)]
    public void WithOneAddressThereIsNothingToAsk(InviteAudience asked)
    {
        var only = Full with { BedrockHost = null };

        Assert.Equal(InviteAudience.Java, only.Settle(asked));
        Assert.Equal(only.Message(InviteAudience.Java, "g"), only.Message(asked, "g"));
        Assert.Equal(InviteAudience.Bedrock, (Full with { JavaAddress = "" }).Settle(InviteAudience.Java));
    }

    [Fact]
    public void AnUnknownVersionIsLeftOut() => In("en", () =>
    {
        Assert.DoesNotContain("Version", (Full with { Version = "" }).Message(InviteAudience.Java, "g"));
        return 0;
    });

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheGuideIsAPageOfTheSiteAndNeverCarriesTheAddress(string language)
    {
        var guide = new Uri(AppLinks.JoinGuide(language));

        Assert.StartsWith(AppLinks.Website, guide.AbsoluteUri);
        Assert.Empty(guide.Query);
        Assert.Empty(guide.Fragment);
        Assert.True(File.Exists(Path.Combine(LocalizationTests.RepoRoot(), "web",
                Path.Combine(guide.AbsolutePath.Trim('/').Split('/')), "index.html")),
            guide + " is linked from the app and is not in web/");
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheLinksCarryTheWholeMessageAndFitWhereTheyHaveTo(string language)
    {
        var guide = AppLinks.JoinGuide(language);
        foreach (var app in new[] { true, false })
            foreach (var channel in Enum.GetValues<InviteChannel>().Where(InviteSender.TakesText))
            {
                var link = In(language, () => InviteSender.Address(channel, Full, InviteAudience.Anyone, guide, app));

                var read = Uri.UnescapeDataString(link);
                Assert.Contains(Java, read);
                Assert.Contains(guide, read);
                Assert.Equal(1, read.Split(guide).Length - 1);
                Assert.True(link.Length < 2000, $"{channel} in {language}: {link.Length}");
            }
    }

    [Theory]
    [InlineData(InviteChannel.WhatsApp, "whatsapp://send?text=", "https://wa.me/?text=")]
    [InlineData(InviteChannel.Telegram, "tg://msg_url?url=", "https://t.me/share/url?url=")]
    [InlineData(InviteChannel.Discord, "discord://-/channels/@me", "https://discord.com/channels/@me")]
    [InlineData(InviteChannel.Mail, "mailto:?subject=", "mailto:?subject=")]
    public void ItOpensTheAppWhenThereIsOneAndItsPageOtherwise(InviteChannel channel, string app, string web)
    {
        foreach (var installed in new[] { true, false })
        {
            var opened = new List<string>();
            var sender = new InviteSender { HasApp = _ => installed, Launch = a => { opened.Add(a); return true; } };

            Assert.True(sender.Open(channel, Full, InviteAudience.Java, "https://example.org/g"));
            Assert.StartsWith(installed ? app : web, Assert.Single(opened));
        }
    }

    [Fact]
    public void AMailHasTheLineBreaksItsStandardAsksFor()
    {
        var link = InviteSender.Address(InviteChannel.Mail, Full, InviteAudience.Java, "https://example.org/g", app: true);

        Assert.Contains("%0D%0A", link);
        Assert.DoesNotContain("\n", Uri.UnescapeDataString(link).Replace("\r\n", ""));
    }

    [Fact]
    public void WhatTheServerIsCalledCannotAddAnythingToTheLink()
    {
        var odd = Full with { JavaAddress = "a&text=b#c?d=e" };

        var link = InviteSender.Address(InviteChannel.Telegram, odd, InviteAudience.Java, "https://example.org/g", app: true);

        Assert.Equal(2, link.Split('=').Length - 1);   // url= and text=
        Assert.DoesNotContain("#", link);
    }
}

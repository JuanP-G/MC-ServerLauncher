using System.Text.Json;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using Xunit;

namespace McServerLauncher.Tests;

/// <summary>What Playit announces about the account and about a tunnel that is going away.</summary>
public class PlayitNoticeTests
{
    private static JsonElement Json(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    [Fact]
    public void RunData_CarriesTheAccountStatus()
    {
        var data = PlayitApiService.ParseRunData(Json("""{"agent_id":"a","account_status":"email-not-verified"}"""));

        Assert.Equal("email-not-verified", data.AccountStatus);
        Assert.Equal("", PlayitApiService.ParseRunData(Json("""{"agent_id":"a"}""")).AccountStatus);
    }

    [Fact]
    public void TheListsExpiryNotice_ReachesTheTunnel()
    {
        var ports = PlayitApiService.ParsePorts(Json("""
            {"tunnels":[
              {"id":"t1","alloc":{"status":"allocated","data":{}},
               "origin":{"data":{"local_port":25565,"agent_id":"a"}},
               "expire_notice":{"disable_at":"2026-12-10T10:00:00Z","remove_at":"2026-12-20T10:00:00Z","reason":"requires-premium"}},
              {"id":"t2","expire_notice":null}
            ]}
            """));

        var tunnel = Assert.Single(PlayitApiService.WithBlocked([], ports, "a"));
        Assert.NotNull(tunnel.Expiry);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero), tunnel.Expiry!.RemoveAt);
        Assert.Equal("requires-premium", tunnel.Expiry.Reason);
        Assert.Single(ports.Expiries);
    }

    [Fact]
    public void TheList_SaysWhetherATunnelIsSwitchedOff()
    {
        var ports = PlayitApiService.ParsePorts(Json("""
            {"tunnels":[
              {"id":"off","active":false,"alloc":{"status":"allocated","data":{}},"origin":{"data":{"local_port":1,"agent_id":"a"}}},
              {"id":"on","active":true,"alloc":{"status":"allocated","data":{}},"origin":{"data":{"local_port":2,"agent_id":"a"}}}
            ]}
            """));
        // The run data still says the second one is off: the list is newer.
        var running = new List<PlayitApiService.PlayitTunnel> { new("on", "", 2, null, null, Disabled: true) };

        var tunnels = PlayitApiService.WithBlocked(running, ports, "a");

        Assert.True(tunnels.Single(t => t.Id == "off").Disabled);
        Assert.False(tunnels.Single(t => t.Id == "on").Disabled);
    }

    [Fact]
    public void TheEnableRequest_NamesTheTunnelAndTheState() =>
        Assert.Equal("""{"tunnel_id":"t1","enabled":false}""", PlayitApiService.EnableBody("t1", false));

    [Fact]
    public void Notices_KeepTheirMessageAndOnlyPlayitsLinks()
    {
        var notices = PlayitApiService.ParseNotices(Json("""
            {"notices":[
              {"priority":"x","message":"Verify your email","resolve_link":"https://playit.gg/account"},
              {"message":"Elsewhere","resolve_link":"https://example.com/"},
              {"message":"  "},
              {"resolve_link":"https://playit.gg/"}
            ]}
            """));

        Assert.Equal(
            [new PlayitApiService.PlayitNotice("Verify your email", "https://playit.gg/account"),
             new PlayitApiService.PlayitNotice("Elsewhere", null)], notices);
    }

    [Theory]
    [InlineData("http://playit.gg/x")]
    [InlineData("https://notplayit.gg/x")]
    [InlineData("https://playit.gg.example.com/x")]
    [InlineData("https://playit.gg@example.com/x")]
    [InlineData("file:///c:/windows")]
    [InlineData("/account")]
    [InlineData(null)]
    public void ALinkThatIsNotAPlayitPage_IsNotFollowed(string? link) =>
        Assert.Null(PlayitApiService.PlayitLink(link));

    [Fact]
    public void ExpiryText_SaysOnlyWhatIsStillToCome()
    {
        var notice = new PlayitApiService.ExpireNotice(
            new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero), "over-port-limit");
        var disable = notice.DisableAt.ToLocalTime().ToString("g");

        var before = PlayitStatus.ExpiryText(notice, notice.DisableAt.AddDays(-1));
        var after = PlayitStatus.ExpiryText(notice, notice.DisableAt.AddDays(1));

        Assert.Contains(disable, before);
        Assert.DoesNotContain(disable, after);
        Assert.EndsWith(Localizer.Get("Tun_Expiry_OverLimit"), after);
    }

    [Fact]
    public void TheCard_SaysWhatPlayitReports_OnceEach()
    {
        var card = PlayitAccountStatus.Build(new PlayitAccountStatus.Input(HasAppCode: true,
            Agent: AgentRunState.Running)
        {
            Statuses =
            [
                ("Pa_App_Name", "email-not-verified"),
                ("Pa_Inst_Name", "email-not-verified"),
            ],
        });

        Assert.Equal(Localizer.Get("Pa_Account_Email"), card.Notice);
        Assert.Equal(AccountLevel.Ok, card.Level);   // nothing is stopped by an unverified email
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("something-new")]
    [InlineData("")]
    public void TheCard_IsSilentAboutAHealthyOrUnknownStatus(string status)
    {
        var card = PlayitAccountStatus.Build(new PlayitAccountStatus.Input(HasAppCode: true,
            Agent: AgentRunState.Running)
        {
            Statuses = [("Pa_App_Name", status)],
        });

        Assert.Equal("", card.Notice);
        Assert.Equal(AccountLevel.Ok, card.Level);
    }
}

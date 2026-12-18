using System.Linq;
using System.Net;
using System.Text.Json;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Server.Database;
using Content.Shared.Administration;
using Content.Shared.Database;
using Robust.Shared.Localization;
using Robust.Shared.Network;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusDutyTest
{
    [Test]
    public async Task AcknowledgementDoesNotAnswerOrIdentifyStaffAndFollowUpInvalidatesPendingActions()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var api = server.ResolveDependency<ServerApi>();
        Task<ServerApi.NexusTicketResult> acknowledge = null!;
        Task<ServerApi.NexusTicketResult> relinked = null!;
        Task<ServerApi.NexusTicketResult> close = null!;
        await server.WaitAssertion(() =>
        {
            var tickets = server.System<CMUTicketSystem>();
            tickets.Reset();
            var player = new NetUserId(Guid.NewGuid());
            var staffId = new NetUserId(Guid.NewGuid());
            var actor = new NexusIdentity(staffId.UserId, 10000000001UL);
            var staff = new ServerApi.NexusStaffAccess(staffId, "SecretName", new AdminData
                { Active = true, Flags = AdminFlags.Adminhelp }, null);
            var began = DateTime.UtcNow;
            var ticket = tickets.RecordMessage(player, player, "Colonist", "Formatted", false, true, began, "My question")!;
            var queue = JsonSerializer.SerializeToElement(api.NexusTicketQueue(staff, false, "waiting", 0));
            var row = queue.GetProperty("tickets")[0];
            var version = row.GetProperty("version").GetString();
            Assert.That(row.GetProperty("waiting").GetBoolean(), Is.True);
            Assert.That(row.GetProperty("latestPlayerPreview").GetString(), Is.Null);
            Assert.That(row.GetProperty("canAcknowledge").GetBoolean(), Is.True);
            Assert.That(row.GetProperty("canAssign").GetBoolean(), Is.False);
            Assert.That(row.GetProperty("waitingSince").GetDateTime(), Is.EqualTo(began));

            var request = new ServerApi.NexusTicketRequest(queue.GetProperty("instance").GetGuid(),
                queue.GetProperty("round").GetInt32(), ticket.Id, player.UserId, Guid.NewGuid(), "acknowledge", null, false,
                version, api.NexusDutyKey(staffId));
            relinked = api.StartNexusTicketAction(actor, staff, request with { ExpectedActor = api.NexusDutyKey(player) });
            Assert.That(Summary().GetProperty("acknowledged").GetBoolean(), Is.False);
            acknowledge = api.StartNexusTicketAction(actor, staff, request);
            Assert.That(acknowledge.IsCompletedSuccessfully, Is.True);
            Assert.That(api.StartNexusTicketAction(actor, staff, request), Is.SameAs(acknowledge));
            var claimed = Summary();
            Assert.That(claimed.GetProperty("acknowledged").GetBoolean(), Is.True);
            Assert.That(claimed.GetProperty("waiting").GetBoolean(), Is.True);
            Assert.That(claimed.GetProperty("canAcknowledge").GetBoolean(), Is.False);
            Assert.That(claimed.GetProperty("canAssign").GetBoolean(), Is.True);
            Assert.That(claimed.GetProperty("version").GetString(), Is.Not.EqualTo(version));
            var personal = JsonSerializer.SerializeToElement(api.NexusPersonalTicket(player, 0));
            Assert.That(personal.GetProperty("total").GetInt32(), Is.EqualTo(2));
            Assert.That(personal.GetProperty("history")[0].GetProperty("text").GetString(),
                Is.EqualTo(Loc.GetString("cmu-ahelp-ticket-acknowledge-text")));
            Assert.That(personal.GetRawText(), Does.Not.Contain("SecretName"));
            var nativeAck = tickets.GetHistory(player).Single(message => message.TrueSender == staffId);
            var line = JsonSerializer.SerializeToElement(ServerApi.NexusStaffLine(tickets.GetTicket(player), nativeAck));
            Assert.That(line.GetProperty("kind").GetString(), Is.EqualTo("acknowledge"));
            Assert.That(line.GetProperty("authorName").GetString(), Is.EqualTo("SecretName"));

            var replyTime = began.AddSeconds(3);
            tickets.RecordMessage(player, staffId, "SecretName", "[color=red]SecretName[/color]: Done",
                false, true, replyTime, "Done");
            var answered = Summary();
            Assert.That(answered.GetProperty("waiting").GetBoolean(), Is.False);
            Assert.That(answered.GetProperty("latestPlayerPreview").GetString(), Is.Null);
            Assert.That(answered.GetProperty("waitingSince").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(tickets.NexusActivity(ticket).FirstReplyAt, Is.EqualTo(replyTime));
            var second = began.AddSeconds(5);
            tickets.RecordMessage(player, player, "Colonist", "Again", false, true, second, "Again");
            var followUp = new string('я', 119);
            tickets.RecordMessage(player, player, "Colonist", "Formatted", false, true, second.AddSeconds(1), followUp + "🚁 more");
            var latest = Summary().GetProperty("version").GetString();
            tickets.RecordMessage(player, staffId, "SecretName", "Confidential", true, false, second.AddSeconds(3));
            tickets.RecordSystemLine(player,
                new SharedBwoinkSystem.BwoinkTextMessage(player, SharedBwoinkSystem.SystemUserId, "Disconnected"));
            var waiting = JsonSerializer.SerializeToElement(api.NexusTicketQueue(staff, false, "waiting", 0));
            var active = waiting.GetProperty("tickets")[0];
            Assert.That(active.GetProperty("preview").GetString(), Is.EqualTo("My question"));
            Assert.That(active.GetProperty("latestPlayerPreview").GetString(), Is.EqualTo(followUp));
            Assert.That(active.GetProperty("waitingSince").GetDateTime(), Is.EqualTo(second));
            Assert.That(active.GetProperty("lastActivity").GetDateTime(), Is.EqualTo(second.AddSeconds(1)));
            Assert.That(active.GetProperty("version").GetString(), Is.EqualTo(latest));
            var stale = request with
            {
                OperationId = Guid.NewGuid(), Action = "close", Text = "Out of date", Confirmed = true,
                ExpectedVersion = answered.GetProperty("version").GetString(),
            };
            close = api.StartNexusTicketAction(actor, staff, stale);
            Assert.That(close.IsCompletedSuccessfully, Is.True);
            var duty = JsonSerializer.SerializeToElement(api.NexusTicketQueue(staff, true, null, 0));
            // CMU14: the duty feed and the queue must agree on ticket identity across lobby start.
            Assert.That(duty.GetProperty("tickets")[0].GetProperty("openedAt").GetDateTime(),
                Is.EqualTo(row.GetProperty("OpenedAt").GetDateTime()));
            Assert.That(duty.GetProperty("counts").GetProperty("waiting").GetInt32(), Is.EqualTo(1));
            Assert.That(duty.GetProperty("counts").GetProperty("mine").GetInt32(), Is.EqualTo(1));
            Assert.That(duty.GetProperty("tickets")[0].GetProperty("owner").GetString(), Is.EqualTo(api.NexusDutyKey(staffId)));
            Assert.That(duty.GetProperty("tickets")[0].TryGetProperty("latestPlayerPreview", out _), Is.False);
            Assert.That(duty.GetRawText(), Does.Not.Contain("SecretName").And.Not.Contain("Colonist")
                .And.Not.Contain("Again").And.Not.Contain(staffId.UserId.ToString()).And.Not.Contain(player.UserId.ToString()));

            var other = new NetUserId(Guid.NewGuid());
            tickets.TryClaim(player, other, "Other");
            tickets.TryClaim(player, staffId, "SecretName");
            Assert.That(tickets.NexusVersionMatches(tickets.GetTicket(player)!, latest), Is.False);
            tickets.RecordMessage(player, player, "Colonist", "Collision", false, true, second.AddSeconds(1), "Collision");
            Assert.That(Summary().GetProperty("latestPlayerPreview").GetString(), Is.Null);
            tickets.RecordMessage(player, player, "Colonist", "No visible body", false, true, second.AddSeconds(4));
            Assert.That(Summary().GetProperty("latestPlayerPreview").GetString(), Is.Null);
            tickets.RecordMessage(player, player, "Colonist", "Again", false, true, second.AddSeconds(5), "Still waiting");
            Assert.That(Summary().GetProperty("latestPlayerPreview").GetString(), Is.EqualTo("Still waiting"));
            tickets.TryClose(player, staffId, "SecretName", "Done");
            Assert.That(Summary().GetProperty("waiting").GetBoolean(), Is.False);
            Assert.That(Summary().GetProperty("latestPlayerPreview").GetString(), Is.Null);
            Assert.That(tickets.GetNexusTicketPage(staffId, "waiting", 0, 25)!.Value.Total, Is.Zero);
            var fresh = tickets.RecordMessage(player, player, "Colonist", "New", false, true, second.AddMinutes(2), "New")!;
            Assert.That(tickets.NexusActivity(fresh).FirstReplyAt, Is.Null);
            Assert.That(tickets.NexusActivity(fresh).WaitingSince, Is.EqualTo(second.AddMinutes(2)));
            tickets.Reset();

            JsonElement Summary() => JsonSerializer.SerializeToElement(api.NexusTicketSummary(tickets.GetTicket(player)!, staff, tickets));
        });
        Assert.That((await relinked).Status, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await acknowledge).Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await close).Status, Is.EqualTo(HttpStatusCode.Conflict));
        await pair.CleanReturnAsync();
    }

    [Test]
    public void BanVersionTracksEditsAndSharedOrNetworkBansCannotBeChanged()
    {
        var user = new NetUserId(Guid.NewGuid());
        var when = DateTimeOffset.UtcNow;
        var ban = Ban();
        Assert.That(ServerApi.NexusSingleBan(ban, user, when), Is.True);
        Assert.That(ServerApi.NexusSingleBan(Ban(shared: true), user, when), Is.False);
        Assert.That(ServerApi.NexusSingleBan(Ban(network: true), user, when), Is.False);
        var expiry = when.AddMinutes(1);
        var temporary = Ban(expires: expiry);
        Assert.That(ServerApi.NexusSingleBan(temporary, user, expiry.AddTicks(-1)), Is.True);
        Assert.That(ServerApi.NexusSingleBan(temporary, user, expiry), Is.False);
        Assert.That(ServerApi.NexusSingleBan(temporary, user, expiry.AddTicks(1)), Is.False);
        Assert.That(ServerApi.NexusBanVersion(ban), Is.EqualTo(ServerApi.NexusBanVersion(Ban())));
        Assert.That(ServerApi.NexusBanVersion(ban), Is.Not.EqualTo(ServerApi.NexusBanVersion(Ban("Edited"))));
        Assert.That(ServerApi.NexusBanVersion(ban), Is.Not.EqualTo(ServerApi.NexusBanVersion(Ban(expires: when.AddMinutes(30)))));

        BanDef Ban(string reason = "Initial", bool shared = false, bool network = false, DateTimeOffset? expires = null)
            => new(42, BanType.Server, shared ? [user, new NetUserId(Guid.NewGuid())] : [user],
                network ? [(IPAddress.Loopback, 32)] : [], [], when, expires, [], TimeSpan.Zero,
                reason, NoteSeverity.None, null, null);
    }

    [Test]
    public void RoleBanCacheUsesNewExpiryAndPreservesOtherRestrictions()
    {
        var user = new NetUserId(Guid.NewGuid());
        var now = DateTimeOffset.UtcNow;
        var original = RoleBan(1, now.AddMinutes(1));
        var other = RoleBan(2, null);
        var edited = RoleBan(1, now.AddHours(1));
        var cached = new List<BanDef> { original, other };
        BanManager.ReplaceNexusRoleBan(cached, user, 1, edited, now);
        Assert.That(cached, Is.EquivalentTo(new[] { other, edited }));
        BanManager.ReplaceNexusRoleBan(cached, user, 1, edited, now.AddHours(1));
        Assert.That(cached, Is.EquivalentTo(new[] { other }));

        BanDef RoleBan(int id, DateTimeOffset? expires)
            => new(id, BanType.Role, [user], [], [], now, expires, [], TimeSpan.Zero,
                "Role", NoteSeverity.None, null, null, roles: [new("Job", $"Role{id}")]);
    }
}

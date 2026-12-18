using System.Linq;
using System.Text.Json;
using Content.Server.Administration;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Shared.Network;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusTicketLifecycleTest
{
    [Test]
    public async Task QueueCountsAndOwnershipApplyBeforePaginationAndPrivateHistoryExcludesStaffMessages()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var api = server.ResolveDependency<ServerApi>();
            var tickets = server.System<CMUTicketSystem>();
            tickets.Reset();
            var admin = new NetUserId(Guid.NewGuid());
            var other = new NetUserId(Guid.NewGuid());
            var staff = new ServerApi.NexusStaffAccess(admin, "Duty", new AdminData
                { Active = true, Flags = AdminFlags.Adminhelp }, null);
            var mine = Open();
            var theirs = Open();
            var free = Open();
            var closed = Open();

            tickets.RecordMessage(mine.Player, admin, "Duty", "Staff text", true, false, DateTime.UtcNow,
                playerVisibleText: "Do not expose");
            tickets.RecordMessage(mine.Player, admin, "Duty", "Internal format", false, false, DateTime.UtcNow,
                playerVisibleText: "Reply");
            tickets.TryClaim(theirs.Player, other, "Duty");
            tickets.TryClaim(closed.Player, admin, "Duty");
            tickets.TryClose(closed.Player, admin, "Duty", "Resolved");

            AssertPage(null, 4, 0, closed.Id);
            AssertPage("active", 3, 0, theirs.Id);
            AssertPage("active", 3, 1, free.Id);
            AssertPage("active", 3, 2, mine.Id);
            AssertPage("waiting", 2, 0, theirs.Id);
            AssertPage("mine", 1, 0, mine.Id);
            AssertPage("open", 1, 0, free.Id);
            AssertPage("closed", 1, 0, closed.Id);
            Assert.That(tickets.GetNexusTicketPage(admin, "mine", 1, 1)!.Value.Tickets, Is.Empty);
            Assert.That(tickets.GetNexusTicketPage(admin, "unknown", 0, 1), Is.Null);

            var summary = Summary(mine.Player);
            Assert.That(summary.GetProperty("claimedByMe").GetBoolean(), Is.True);
            Assert.That(summary.GetProperty("answered").GetBoolean(), Is.True);
            Assert.That(summary.GetProperty("preview").GetString(), Is.EqualTo("Request"));
            foreach (var ticket in new[] { theirs, free, closed })
            {
                var row = Summary(ticket.Player);
                Assert.That(row.GetProperty("claimedByMe").GetBoolean(), Is.False);
            }

            var personal = JsonSerializer.SerializeToElement(api.NexusPersonalTicket(mine.Player, 0));
            Assert.That(personal.GetProperty("instance").GetGuid(), Is.Not.EqualTo(Guid.Empty));
            Assert.That(personal.GetProperty("round").GetInt32(), Is.EqualTo(server.System<GameTicker>().RoundId));
            Assert.That(personal.GetProperty("total").GetInt32(), Is.EqualTo(2));
            var history = personal.GetProperty("history").EnumerateArray().ToArray();
            Assert.That(history.Select(line => line.GetProperty("text").GetString()), Is.EqualTo(new[] { "Reply", "Request" }));
            Assert.That(history.Select(line => line.GetProperty("fromMe").GetBoolean()), Is.EqualTo(new[] { false, true }));
            Assert.That(personal.GetRawText(), Does.Not.Contain("Duty").And.Not.Contain("Do not expose"));
            var next = JsonSerializer.SerializeToElement(api.NexusPersonalTicket(mine.Player, 1));
            Assert.That(next.GetProperty("total").GetInt32(), Is.EqualTo(2));
            Assert.That(next.GetProperty("history").GetArrayLength(), Is.EqualTo(1));

            var at = closed.OpenedAt.AddSeconds(1);
            var first = new string('я', 119);
            tickets.RecordMessage(closed.Player, closed.Player, "Colonist", "Internal", false, true, at,
                playerVisibleText: first + "🚁 second ticket");
            tickets.RecordMessage(closed.Player, admin, "Duty", "Admin reply", false, false, at, playerVisibleText: "Admin reply");
            tickets.RecordMessage(closed.Player, closed.Player, "Colonist", "Later", false, true, at.AddSeconds(1),
                playerVisibleText: "Later");
            Assert.That(Summary(closed.Player).GetProperty("preview").GetString(), Is.EqualTo(first));

            tickets.RecordMessage(closed.Player, closed.Player, "Colonist", "Ambiguous", false, true, at,
                playerVisibleText: "Ambiguous");
            Assert.That(Summary(closed.Player).GetProperty("preview").ValueKind, Is.EqualTo(JsonValueKind.Null));

            var missing = new NetUserId(Guid.NewGuid());
            tickets.RecordMessage(missing, missing, "Colonist", "Internal only", false, true, at);
            tickets.RecordMessage(missing, admin, "Duty", "Admin reply", false, false, at, playerVisibleText: "Admin reply");
            Assert.That(Summary(missing).GetProperty("preview").ValueKind, Is.EqualTo(JsonValueKind.Null));
            tickets.Reset();

            JsonElement Summary(NetUserId player) => JsonSerializer.SerializeToElement(
                api.NexusTicketSummary(tickets.GetTicket(player)!, staff, tickets));

            CMUTicketInfo Open()
            {
                var player = new NetUserId(Guid.NewGuid());
                return tickets.RecordMessage(player, player, "Colonist", "Internal", false, true, DateTime.UtcNow,
                    playerVisibleText: "Request")!;
            }

            void AssertPage(string? filter, int count, int offset, int id)
            {
                var result = tickets.GetNexusTicketPage(admin, filter, offset, 1)!.Value;
                Assert.That(result.Total, Is.EqualTo(count));
                Assert.That(result.Tickets.Single().Id, Is.EqualTo(id));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TransferAndReopenPreserveTheTicketAndItsHistory()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var system = server.System<CMUTicketSystem>();
            system.Reset();
            var player = new NetUserId(Guid.NewGuid());
            var firstAdmin = new NetUserId(Guid.NewGuid());
            var assignee = new NetUserId(Guid.NewGuid());
            var opened = system.RecordMessage(player, player, "Colonist", "Test request", false, true, DateTime.Now,
                playerVisibleText: "Plain message")!;
            system.RecordMessage(player, firstAdmin, "Initial", "Staff note", true, false,
                DateTime.Now, playerVisibleText: "Hidden text");

            Assert.That(system.TryClaim(player, firstAdmin, "Initial"), Is.EqualTo(CMUTicketActionResult.Success));
            Assert.That(system.NexusAssign(player, firstAdmin, "Initial", assignee, "Assignee"),
                Is.EqualTo(CMUTicketActionResult.Success));
            Assert.That(system.GetTicket(player)!.ClaimedBy, Is.EqualTo(assignee));
            Assert.That(system.TryClose(player, assignee, "Assignee", "Resolved"), Is.EqualTo(CMUTicketActionResult.Success));
            Assert.That(system.NexusReopen(player, assignee, "Assignee", "Follow-up"),
                Is.EqualTo(CMUTicketActionResult.Success));
            var reopened = system.GetTicket(player)!;
            Assert.That(reopened.Id, Is.EqualTo(opened.Id));
            Assert.That(reopened.Status, Is.EqualTo(CMUTicketStatus.Open));
            Assert.That(reopened.ClaimedBy, Is.Null);
            Assert.That(system.GetHistory(player), Has.Some.Matches<CMUTicketMessageEntry>(
                line => line.Text == "Test request" && line.PlayerVisibleText == "Plain message"));
            Assert.That(system.GetHistory(player), Has.Some.Matches<CMUTicketMessageEntry>(
                line => line.Text == "Staff note" && line.PlayerVisibleText == null));
            Assert.That(system.GetHistory(player), Has.None.Matches<CMUTicketMessageEntry>(
                line => line.PlayerVisibleText == "Hidden text"));
            var secondPlayer = new NetUserId(Guid.NewGuid());
            var second = system.RecordMessage(secondPlayer, secondPlayer, "Other colonist", "Second ticket", false,
                false, DateTime.UtcNow)!;
            Assert.That(system.FindTicket(opened.Id)?.Player, Is.EqualTo(player));
            Assert.That(system.FindTicket(second.Id)?.Player, Is.EqualTo(secondPlayer));
            Assert.That(system.FindTicket(int.MaxValue), Is.Null);
            Assert.That(system.TicketCount, Is.EqualTo(2));
            Assert.That(system.GetTicketPage(0, 1).Single().Id, Is.EqualTo(second.Id));
            Assert.That(system.GetTicketPage(1, 1).Single().Id, Is.EqualTo(opened.Id));
            system.Reset();
        });
        await pair.CleanReturnAsync();
    }
}

using System.Linq;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Shared.Network;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusTicketLifecycleTest
{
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

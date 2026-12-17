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
            system.Reset();
        });
        await pair.CleanReturnAsync();
    }
}

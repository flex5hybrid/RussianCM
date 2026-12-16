using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Fax;
using Content.Shared.CMU14.Paper;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Fax;
using Content.Shared.Fax.Components;
using Content.Shared.Paper;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.BugReports;

[TestFixture]
public sealed class CMUFaxTemplateTest : GameTest
{
    [Test]
    public async Task ManualFaxKeepsTheOriginalLetterhead()
    {
        var map = await Pair.CreateTestMap();
        EntityUid sender = default, receiver = default;
        await Server.WaitPost(() =>
        {
            sender = SSpawnAtPosition("CMUPortableFaxDeployed", map.GridCoords);
            receiver = SSpawnAtPosition("CMFax", map.GridCoords);
            SComp<FaxMachineComponent>(receiver).PrintingTime = 0.01f;
            Server.System<FaxSystem>().Refresh(sender);
        });
        await Server.WaitRunTicks(10);
        await Server.WaitAssertion(() =>
        {
            var user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var sheet = SSpawnAtPosition("CMUPaperPROVOST", map.GridCoords);
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(sender, "Paper", sheet, user), Is.True);
            var fax = Server.System<FaxSystem>();
            fax.SetDestination(sender, SComp<DeviceNetworkComponent>(receiver).Address);
            fax.Send(sender, SComp<FaxMachineComponent>(sender), new FaxSendMessage { Actor = user });
            SEntMan.DeleteEntity(sheet);
        });
        await Server.WaitRunTicks(15);
        await Server.WaitAssertion(() =>
        {
            var received = Server.System<EntityLookupSystem>().GetEntitiesInRange<PaperComponent>(map.GridCoords, 1f).Single();
            Assert.That(SComp<MetaDataComponent>(received.Owner).EntityPrototype?.ID, Is.EqualTo("CMUPaperPROVOST"));
        });
    }

    [Test]
    public async Task PrinterAcceptsEveryToolTemplateAndFallsBackForUnrelatedEntities()
    {
        var map = await Pair.CreateTestMap();
        string[] templates = [];
        EntityUid receiver = default;
        await Server.WaitAssertion(() =>
        {
            receiver = SSpawnAtPosition("CMFax", map.GridCoords);
            var machine = SComp<FaxMachineComponent>(receiver);
            machine.PrintingTime = 0.001f;
            var tool = SSpawnAtPosition("CMUUniversalPaperTool", map.GridCoords);
            templates = SComp<UniversalPaperToolComponent>(tool).Templates.Select(t => t.Prototype.Id).ToArray();
            Assert.That(templates, Is.Not.Empty);
            foreach (var template in templates.Append("CMMobHuman"))
                machine.PrintingQueue.Enqueue(new FaxPrintout("Test", "Sheet", prototypeId: template));
        });
        await Server.WaitRunTicks((templates.Length + 1) * 2 + 10);
        await Server.WaitAssertion(() =>
        {
            var received = Server.System<EntityLookupSystem>().GetEntitiesInRange<PaperComponent>(map.GridCoords, 1f);
            var ordinary = SComp<FaxMachineComponent>(receiver).PrintPaperId.Id;
            Assert.That(received.Select(sheet => SComp<MetaDataComponent>(sheet.Owner).EntityPrototype?.ID),
                Is.EquivalentTo(templates.Append(ordinary)));
        });
    }
}

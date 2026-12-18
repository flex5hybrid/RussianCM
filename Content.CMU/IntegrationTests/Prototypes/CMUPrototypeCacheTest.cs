using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Chemistry.Reagent;
using Content.Shared._RMC14.Marines.Access;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Prototypes;

public sealed class CMUPrototypeCacheTest : GameTest
{
    [Test]
    public async Task ReagentCopiesKeepPrototypeDataOnBothSides()
    {
        await Server.WaitAssertion(() => CheckReagents(SProtoMan, Server.System<RMCReagentSystem>()));
        await Client.WaitAssertion(() => CheckReagents(CProtoMan, Client.System<RMCReagentSystem>()));
    }

    private static void CheckReagents(IPrototypeManager prototypes, RMCReagentSystem reagents)
    {
        foreach (var prototype in prototypes.EnumeratePrototypes<ReagentPrototype>())
        {
            var copy = reagents.Index(prototype.ID);
            Assert.That(copy, Is.Not.SameAs(prototype));
            Assert.That(copy.ID, Is.EqualTo(prototype.ID));
            Assert.That(copy.SubstanceColor, Is.EqualTo(prototype.SubstanceColor), prototype.ID);
            Assert.That(copy.PricePerUnit, Is.EqualTo(prototype.PricePerUnit), prototype.ID);
        }
    }

    [Test]
    public async Task UnconfiguredConsoleBuildsAccessAndJobListsFromPrototypes()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            // Start without preset lists so the terminal must populate them from both caches.
            var uid = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var console = SEntMan.AddComponent<IdModificationConsoleComponent>(uid);
            Assert.That(console.AccessGroups.Contains("RMCBaseEngineeringAccess"), Is.True);
            Assert.That(console.AccessList.Contains("CMAccessEngineering"), Is.True);
            Assert.That(console.HiddenAccessList.Contains("RMCAccessSynth"), Is.True);
            Assert.That(console.AccessList.Contains("RMCAccessSynth"), Is.False);
            Assert.That(console.JobGroups.Contains("RMCBaseEngineeringJob"), Is.True);
            Assert.That(console.JobList.Contains("Rifleman"), Is.True);
            Assert.That(console.JobGroups.Contains("RMCBaseHidden"), Is.False);
        });
    }
}

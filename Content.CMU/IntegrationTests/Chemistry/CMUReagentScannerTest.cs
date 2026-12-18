using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared.Chemistry;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Chemistry;

[TestFixture]
public sealed class CMUReagentScannerTest : GameTest
{
    private bool CanScan(EntityUid user)
    {
        var ev = new SolutionScanEvent();
        SEntMan.EventBus.RaiseLocalEvent(user, ev);
        return ev.CanScan;
    }

    [Test]
    public async Task ReagentGogglesScanWhenWornBySomeoneWithMedicalTraining()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var goggles = SEntMan.SpawnEntity("CMUGlassesReagentHUDBlue", map.GridCoords);
            Server.System<SkillsSystem>().SetSkill(user, "RMCSkillMedical", 1);

            Assert.That(CanScan(user), Is.False);
            Assert.That(Server.System<InventorySystem>().TryEquip(user, goggles, "eyes", true, true), Is.True);
            Assert.That(CanScan(user), Is.True);
        });
    }

    [Test]
    public async Task HandheldReagentScannerScansWhileHeld()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var scanner = SEntMan.SpawnEntity("CMUReagentScanner", map.GridCoords);

            Assert.That(CanScan(user), Is.False);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(user, scanner), Is.True);
            Assert.That(CanScan(user), Is.True);
        });
    }
}

using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Visor;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.CMU14.Visor;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;

namespace Content.IntegrationTests.CMU14.Visor;

public sealed class CMUHelmetHudPreferencesTest : GameTest
{
    [Test]
    public async Task SquadOpticRestoresSelectionsAfterCycling()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var marine = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var rifle = SSpawnAtPosition("WeaponRifleM4SPR", map.GridCoords);
            var helmet = SSpawnAtPosition("ArmorHelmetM10", map.GridCoords);
            var actions = Server.System<SharedActionsSystem>();
            var inventory = Server.System<InventorySystem>();
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(marine, rifle), Is.True);
            Assert.That(inventory.TryEquip(marine, helmet, "head", force: true), Is.True);

            Cycle();
            var visor = SComp<CMUSquadVisorWearerComponent>(marine);
            Assert.That(SEntMan.HasComponent<CMUSquadVisorIFFGunComponent>(rifle), Is.True);
            Toggle(visor.IffAction);
            Toggle(visor.GrenadeAction);
            Toggle(visor.MotionLinkAction);
            Toggle(visor.AmmoHudAction);

            Cycle();
            Assert.That(SEntMan.HasComponent<CMUSquadVisorWearerComponent>(marine), Is.False);
            Cycle();
            visor = SComp<CMUSquadVisorWearerComponent>(marine);
            Assert.That(SEntMan.HasComponent<CMUSquadVisorIFFGunComponent>(rifle), Is.False);
            Assert.That(IsToggled(visor.IffAction), Is.False);
            Assert.That(IsToggled(visor.GrenadeAction), Is.False);
            Assert.That(IsToggled(visor.MotionLinkAction), Is.False);
            Assert.That(IsToggled(visor.AmmoHudAction), Is.False);

            Toggle(visor.IffAction);
            Cycle();
            Assert.That(SEntMan.HasComponent<CMUSquadVisorIFFGunComponent>(rifle), Is.False);
            Cycle();
            visor = SComp<CMUSquadVisorWearerComponent>(marine);
            Assert.That(IsToggled(visor.IffAction), Is.True);
            Assert.That(SEntMan.HasComponent<CMUSquadVisorIFFGunComponent>(rifle), Is.True);
            Assert.That(IsToggled(visor.AmmoHudAction), Is.False);

            var nextWearer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Assert.That(inventory.TryUnequip(marine, "head", force: true), Is.True);
            Assert.That(inventory.TryEquip(nextWearer, helmet, "head", force: true), Is.True);
            Assert.That(IsToggled(SComp<CMUSquadVisorWearerComponent>(nextWearer).AmmoHudAction), Is.True);

            void Cycle() => SEntMan.EventBus.RaiseLocalEvent(helmet, new CycleVisorActionEvent { Performer = marine });
            void Toggle(EntityUid? action) => actions.PerformAction(marine, actions.GetAction(action)!.Value);
            bool IsToggled(EntityUid? action) => SComp<ActionComponent>(action!.Value).Toggled;
        });
    }
}

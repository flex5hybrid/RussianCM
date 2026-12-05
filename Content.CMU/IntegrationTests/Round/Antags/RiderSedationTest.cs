#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions;
using Content.Shared.Bed.Sleep;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.CMU14.Round.Antags.Rider;
using Content.Shared.CombatMode;
using Content.Shared.StatusEffectNew;

namespace Content.IntegrationTests.CMU14.Round.Antags;

[TestFixture]
public sealed class RiderSedationTest : GameTest
{
    private void Sting(EntityUid rider, EntityUid victim)
    {
        var actions = Server.System<SharedActionsSystem>();
        var action = actions.GetAction(SComp<RiderComponent>(rider).SedateAction)!.Value;
        actions.PerformAction(rider, action, new RiderSedateTargetActionEvent { Target = victim });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExternalStingGivesTimeToEscapeAndCannotStack(bool armored)
    {
        var map = await Pair.CreateTestMap();
        EntityUid rider = default, other = default, victim = default;
        var duration = armored ? 2f : 1f;
        await Server.WaitAssertion(() =>
        {
            rider = SSpawnAtPosition("CMURiderHatchling", map.GridCoords);
            other = SSpawnAtPosition("CMURiderHatchling", map.GridCoords);
            victim = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0)));
            if (armored)
            {
                var armor = SSpawnAtPosition("CMArmorM3Medium", map.GridCoords);
                Assert.That(Server.System<InventorySystem>().TryEquip(victim, armor, "outerClothing", force: true), Is.True);
            }
            Sting(rider, victim);
        });

        await RunSeconds(duration - 0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(victim, "CMURiderSedation"), Is.False);
            Server.System<SharedTransformSystem>().SetCoordinates(victim, map.GridCoords.Offset(new Vector2(3, 0)));
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(victim, "CMURiderSedation"), Is.False);
            Server.System<SharedTransformSystem>().SetCoordinates(victim, map.GridCoords.Offset(new Vector2(0.5f, 0)));
            Sting(rider, victim);
        });

        await RunSeconds(duration + 0.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(victim, "CMURiderSedation"), Is.True);
            var actions = Server.System<SharedActionsSystem>();
            var cooldown = actions.GetAction(SComp<RiderComponent>(rider).SedateAction)!.Value.Comp.Cooldown;
            Assert.That(cooldown!.Value.End - cooldown.Value.Start, Is.EqualTo(TimeSpan.FromSeconds(150)));
            Sting(other, victim);
        });

        await RunSeconds(9f);
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<SleepingComponent>(victim), Is.False));
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<SleepingComponent>(victim), Is.True);
            Assert.That(Server.System<SleepingSystem>().TryWaking(victim), Is.False);
        });

        // A sting begun just before wake-up must not land after the original dose ends.
        await RunSeconds(4.75f);
        await Server.WaitAssertion(() => Sting(other, victim));
        await RunSeconds(2.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<SleepingComponent>(victim), Is.False);
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(victim, "CMURiderSedation"), Is.False);
            var actions = Server.System<SharedActionsSystem>();
            Assert.That(actions.GetAction(SComp<RiderComponent>(other).SedateAction)!.Value.Comp.Cooldown, Is.Null);
        });
    }

    [TestCase(false, true, 30)]
    [TestCase(true, false, 60)]
    public async Task ResilienceUsesHostCombatModeAndSpeechUnlocksResist(bool hostFighting, bool riderFighting,
        int expectedDose)
    {
        var map = await Pair.CreateTestMap();
        EntityUid rider = default, host = default;
        await Server.WaitAssertion(() =>
        {
            rider = SSpawnAtPosition("CMURiderHatchling", map.GridCoords);
            host = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0)));
            Assert.That(Server.System<SleepingSystem>().TrySleeping(host), Is.True);
            var actions = Server.System<SharedActionsSystem>();
            actions.PerformAction(rider, actions.GetAction(SComp<RiderComponent>(rider).LatchAction)!.Value,
                new RiderLatchActionEvent { Target = host });
        });
        await RunSeconds(2.5f);
        await Server.WaitAssertion(() =>
        {
            var ridden = SComp<RiddenComponent>(host);
            ridden.Willing = true;
            Assert.That(Server.System<SleepingSystem>().TryWaking(host), Is.True);
            Assert.That(ridden.ResistAction, Is.Null);
            var speech = new InGameICMessageAttemptEvent(null, InGameICChatType.Speak, "Testing.");
            SEntMan.EventBus.RaiseLocalEvent(rider, ref speech);
            Assert.That(ridden.ResistAction, Is.Not.Null);

            var combat = Server.System<SharedCombatModeSystem>();
            combat.SetInCombatMode(host, hostFighting);
            combat.SetInCombatMode(rider, riderFighting);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(host, "bloodstream", out _, out var blood), Is.True);
            var before = blood!.Volume;
            var actions = Server.System<SharedActionsSystem>();
            actions.PerformAction(rider, actions.GetAction(SComp<RiderComponent>(rider).SurgeAction)!.Value);
            Assert.That((blood.Volume - before).Float(), Is.EqualTo(expectedDose));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task HostedDosePreservesIndependentSleep(bool asleepAtOnset)
    {
        var map = await Pair.CreateTestMap();
        EntityUid rider = default, host = default, externalAction = default;
        await Server.WaitAssertion(() =>
        {
            rider = SSpawnAtPosition("CMURiderHatchling", map.GridCoords);
            host = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0)));
            Assert.That(Server.System<SleepingSystem>().TrySleeping(host), Is.True);
            var comp = SComp<RiderComponent>(rider);
            externalAction = comp.SedateAction!.Value;
            var actions = Server.System<SharedActionsSystem>();
            actions.PerformAction(rider, actions.GetAction(comp.LatchAction)!.Value, new RiderLatchActionEvent { Target = host });
        });
        await RunSeconds(2.5f);
        await Server.WaitAssertion(() =>
        {
            var comp = SComp<RiderComponent>(rider);
            Assert.That(comp.Host, Is.EqualTo(host));
            Assert.That(SEntMan.Deleted(externalAction), Is.True);
            if (!asleepAtOnset)
                Assert.That(Server.System<SleepingSystem>().TryWaking(host), Is.True);
            var grip = comp.Grip;
            var actions = Server.System<SharedActionsSystem>();
            actions.PerformAction(rider, actions.GetAction(comp.SedateAction)!.Value);
            Assert.That(comp.Grip, Is.EqualTo(grip - 40));
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(host, "CMURiderSedation"), Is.True);
        });
        await RunSeconds(11f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<SleepingComponent>(host), Is.True);
            if (!asleepAtOnset)
                Assert.That(Server.System<StatusEffectsSystem>().TryAddStatusEffectDuration(host,
                    SleepingSystem.StatusEffectForcedSleeping, TimeSpan.FromSeconds(15)), Is.True);
        });
        await RunSeconds(6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(host, "CMURiderSedation"), Is.False);
            Assert.That(SEntMan.HasComponent<SleepingComponent>(host), Is.True);
        });
    }
}

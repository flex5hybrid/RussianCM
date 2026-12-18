using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Tackle;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Stunnable;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUNeoCaptureTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestCase("CMU14XenoHaze", 2.4f, 2.7f)]
    [TestCase("CMU14XenoHazeHealer", 2.7f, 3f)]
    public async Task HazeKeepsItsOriginalSettledMarineCarry(string caste, float walk, float sprint)
    {
        var map = await Pair.CreateTestMap();
        EntityUid haze = default;
        await Server.WaitAssertion(() =>
        {
            haze = SEntMan.SpawnEntity(caste, map.GridCoords);
            var marine = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<MarineComponent>(marine);
            var movement = SComp<MovementSpeedModifierComponent>(haze);
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(5f).Within(0.001f));
            Assert.That(Server.System<SharedStunSystem>().TryParalyze(marine, TimeSpan.FromSeconds(10), true), Is.True);
            Assert.That(Server.System<PullingSystem>().TryStartPull(haze, marine), Is.True);
            var pulling = SComp<PullerComponent>(haze);
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(1.75f * pulling.SprintSpeedModifier).Within(0.001f));
        });
        await Pair.RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            var movement = SComp<MovementSpeedModifierComponent>(haze);
            var pulling = SComp<PullerComponent>(haze);
            Assert.That(movement.CurrentWalkSpeed, Is.EqualTo(walk * pulling.WalkSpeedModifier).Within(0.001f));
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(sprint * pulling.SprintSpeedModifier).Within(0.001f));
        });
    }

    [Test]
    public async Task HandoffPausesProgressAndAFreeMarineCanStruggleAgain()
    {
        var map = await Pair.CreateTestMap();
        EntityUid first = default;
        EntityUid second = default;
        EntityUid marine = default;
        NetEntity secondNet = default;
        float initial = 0;
        float settled = 0;
        await Server.WaitAssertion(() =>
        {
            first = SEntMan.SpawnEntity("CMU14XenoSprinter", map.GridCoords);
            second = SEntMan.SpawnEntity("CMU14XenoSprinter", map.GridCoords);
            marine = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<MarineComponent>(marine);
            Assert.That(Server.System<SharedStunSystem>().TryParalyze(marine, TimeSpan.FromSeconds(15), true), Is.True);
            secondNet = SEntMan.GetNetEntity(second);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, second);
            Assert.That(Server.System<PullingSystem>().TryStartPull(first, marine), Is.True);
            initial = SComp<MovementSpeedModifierComponent>(first).CurrentSprintSpeed;
        });

        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<PullingSystem>().TryStopPull(marine, SComp<PullableComponent>(marine)), Is.True));
        await Pair.RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<PullingSystem>().TryStartPull(second, marine), Is.True);
            Assert.That(SComp<MovementSpeedModifierComponent>(second).CurrentSprintSpeed, Is.EqualTo(initial));
        });
        await Pair.RunSeconds(0.65f);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<MovementSpeedModifierComponent>(second).CurrentSprintSpeed, Is.EqualTo(initial),
                "Time spent free must not shorten the struggle."));
        await Pair.RunSeconds(0.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<PullerComponent>(second).Pulling, Is.EqualTo(marine));
            settled = SComp<MovementSpeedModifierComponent>(second).CurrentSprintSpeed;
            Assert.That(settled, Is.GreaterThan(initial), "A handoff must preserve time already held.");
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() => Assert.That(
            CComp<MovementSpeedModifierComponent>(CEntMan.GetEntity(secondNet)).CurrentSprintSpeed, Is.EqualTo(settled)));

        await Server.WaitAssertion(() =>
        {
            var pulling = Server.System<PullingSystem>();
            Assert.That(pulling.TryStopPull(marine, SComp<PullableComponent>(marine)), Is.True);
            Assert.That(pulling.TryStartPull(second, marine), Is.True);
            Assert.That(SComp<MovementSpeedModifierComponent>(second).CurrentSprintSpeed, Is.EqualTo(settled));
            Assert.That(pulling.TryStopPull(marine, SComp<PullableComponent>(marine)), Is.True);
        });
        await Pair.RunSeconds(1.1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<PullingSystem>().TryStartPull(second, marine), Is.True);
            Assert.That(SComp<MovementSpeedModifierComponent>(second).CurrentSprintSpeed, Is.EqualTo(initial));
            Server.System<MobStateSystem>().ChangeMobState(marine, MobState.Critical);
            Assert.That(SComp<MovementSpeedModifierComponent>(second).CurrentSprintSpeed, Is.EqualTo(settled),
                "A casualty no longer struggles.");
        });
    }

    [Test]
    public async Task OrdinaryTackleExpiresSoonerOnMarineThanOnOtherTargets()
    {
        var map = await Pair.CreateTestMap();
        EntityUid marine = default;
        EntityUid other = default;
        await Server.WaitAssertion(() =>
        {
            var sprinter = SEntMan.SpawnEntity("CMU14XenoSprinter", map.GridCoords);
            marine = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            other = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<MarineComponent>(marine);
            SEntMan.RemoveComponent<MarineComponent>(other);
            foreach (var target in new[] { marine, other })
            {
                for (var i = 0; i < 5 && !SEntMan.HasComponent<StunnedComponent>(target); i++)
                {
                    var tackle = new CMDisarmEvent(sprinter);
                    SEntMan.EventBus.RaiseLocalEvent(target, ref tackle);
                }

                Assert.That(SEntMan.HasComponent<StunnedComponent>(target), Is.True);
            }
        });
        await Pair.RunSeconds(5.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<StunnedComponent>(marine), Is.False);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(other), Is.True);
        });
    }
}

using System.Linq;
using Content.Shared.Actions.Components;
using Robust.Shared.GameObjects;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;

namespace Content.IntegrationTests.CMU14.ZLevels;

[TestFixture]
public sealed class CMUXenoLandingKnockdownTest : GameTest
{
    [TestCase("CMXenoWarrior", 20)]
    [TestCase("RMCXenoRavagerBerserker", 20)]
    [TestCase("RMCXenoCrusher", 10)]
    [TestCase("CMXenoSpitter", 10)]
    public async Task JumpCooldownDependsOnPlasmaCapacity(string caste, int seconds)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var xeno = SSpawnAtPosition(caste, map.GridCoords);
            var action = SEntMan.GetComponent<ActionsComponent>(xeno).Actions.Single(uid =>
                SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "CMUActionXenoZJump");
            Assert.That(SEntMan.GetComponent<ActionComponent>(action).UseDelay, Is.EqualTo(TimeSpan.FromSeconds(seconds)));
        });
    }

    [Test]
    public async Task SameLevelJumpOnlyBrieflyKnocksDownVictim()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var victim = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var jumper = SSpawnAtPosition("CMXenoWarrior", map.GridCoords);
            SEntMan.EventBus.RaiseLocalEvent(jumper, new CMUZLevelHitEvent(6, zJump: true, sameLevelJump: true));
            var status = SEntMan.System<StatusEffectsSystem>();
            Assert.That(status.HasStatusEffect(jumper, SharedStunSystem.ParalyzeId), Is.False);
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(jumper), Is.False);
            var recovery = SEntMan.GetComponent<KnockedDownComponent>(victim).NextUpdate - SGameTiming.CurTime;
            Assert.That(recovery, Is.InRange(TimeSpan.FromTicks(1), TimeSpan.FromSeconds(0.5)));
        });
    }

    [TestCase("CMXenoRunner", "CMXenoQueen", true)]
    [TestCase("CMMobHuman", "RMCXenoCrusher", true)]
    [TestCase("CMXenoRunner", "CMXenoRunner", false)]
    public async Task RecoveryDependsOnRelativeSize(string fallerId, string victimId, bool smallerFaller)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var victim = SSpawnAtPosition(victimId, map.GridCoords);
            var faller = SSpawnAtPosition(fallerId, map.GridCoords);
            SEntMan.EventBus.RaiseLocalEvent(faller, new CMUZLevelHitEvent(6));
            var status = SEntMan.System<StatusEffectsSystem>();
            Assert.That(status.TryGetTime(victim, SharedStunSystem.ParalyzeId, out var paralysis), Is.True);
            var duration = paralysis.EndEffectTime - paralysis.StartEffectTime;
            Assert.That(duration, Is.GreaterThan(TimeSpan.Zero));
            // The victim's stun resistance can shorten the effective knockdown further.
            Assert.That(duration <= TimeSpan.FromSeconds(2), Is.EqualTo(smallerFaller));
        });
    }
}

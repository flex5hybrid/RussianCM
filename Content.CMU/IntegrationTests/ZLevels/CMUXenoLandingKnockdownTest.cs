using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;

namespace Content.IntegrationTests.CMU14.ZLevels;

[TestFixture]
public sealed class CMUXenoLandingKnockdownTest : GameTest
{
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

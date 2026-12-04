using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;

namespace Content.IntegrationTests.CMU14.ZLevels;

[TestFixture]
public sealed class CMUXenoLandingKnockdownTest : GameTest
{
    [TestCase("CMXenoRunner", "CMXenoQueen", 2)]
    [TestCase("CMMobHuman", "RMCXenoCrusher", 2)]
    [TestCase("CMXenoRunner", "CMXenoRunner", 10)]
    public async Task RecoveryDependsOnRelativeSize(string fallerId, string victimId, int expectedSeconds)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var victim = SSpawnAtPosition(victimId, map.GridCoords);
            var faller = SSpawnAtPosition(fallerId, map.GridCoords);
            SEntMan.EventBus.RaiseLocalEvent(faller, new CMUZLevelHitEvent(6));
            var status = SEntMan.System<StatusEffectsSystem>();
            Assert.That(status.TryGetTime(victim, SharedStunSystem.ParalyzeId, out var paralysis), Is.True);
            Assert.That(paralysis.EndEffectTime - paralysis.StartEffectTime, Is.EqualTo(TimeSpan.FromSeconds(expectedSeconds)));
        });
    }
}

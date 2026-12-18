using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.CrawlState;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Medical;

[TestFixture]
public sealed class CMUCritCrawlTest : GameTest
{
    [Test]
    public async Task HitsDoNotStopCritCrawlButHalfwayToDeadDoes()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        FixedPoint2 cutoff = default;

        await Server.WaitAssertion(() =>
        {
            human = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var thresholds = Server.System<MobThresholdSystem>();
            Assert.That(thresholds.TryGetThresholdForState(human, MobState.Critical, out var crit), Is.True);
            Assert.That(thresholds.TryGetThresholdForState(human, MobState.Dead, out var dead), Is.True);
            cutoff = crit!.Value + (dead!.Value - crit.Value) / 2;

            Hit(human, crit.Value + 5);
            Assert.That(Server.System<MobStateSystem>().IsCritical(human), Is.True);
        });

        // Past the crawl's activation delay.
        await Pair.RunSeconds(6f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent<ActiveCrawlWhileCritComponent>(human, out var crawl) && crawl.Started,
                Is.True, "a mob just past crit should be crawling");

            // Hit again, staying under the halfway cutoff.
            HitTo(human, cutoff - 5);
            Assert.That(Server.System<MobStateSystem>().IsCritical(human), Is.True);
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent<ActiveCrawlWhileCritComponent>(human, out var crawl) && crawl.Started,
                Is.True, "getting hit below the halfway cutoff shouldn't stop the crawl");

            HitTo(human, cutoff);
            Assert.That(Server.System<MobStateSystem>().IsCritical(human), Is.True);
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveCrawlWhileCritComponent>(human), Is.False,
                "reaching halfway from crit to dead should stop the crawl");
        });
    }

    private void HitTo(EntityUid human, FixedPoint2 total)
    {
        var current = Server.System<DamageableSystem>().GetTotalDamage(human);
        if (total > current)
            Hit(human, total - current);
    }

    private void Hit(EntityUid human, FixedPoint2 amount)
    {
        var hit = new DamageSpecifier { DamageDict = { ["Blunt"] = amount } };
        Server.System<DamageableSystem>().TryChangeDamage(human, hit, ignoreResistances: true);
    }
}

using Content.IntegrationTests.Fixtures;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Projectiles;
using Content.Shared._RMC14.Xenonids.Melee;

namespace Content.IntegrationTests.CMU14.Medical;

public sealed class CMUAttackSeveranceTest : GameTest
{
    [TestCase(false, 0, 5)]
    [TestCase(false, 21, 5)]
    [TestCase(true, 0, 3)]
    [TestCase(true, 21, 3)]
    public async Task BuckshotShellsToSeverHand(bool pointBlank, int previousDamage, int expectedShells)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var pellet = SSpawnAtPosition("CMPelletShotgunBuckshot", map.GridCoords);
            var body = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var medical = Server.System<CMUMedicalBodyIndexSystem>();
            var key = new CMUMedicalBodyPartKey(BodyPartType.Hand, BodyPartSymmetry.Right);
            Assert.That(medical.TryGetBodyPart(body, key, out var hand), Is.True);
            var health = Server.System<SharedBodyPartHealthSystem>();
            var projectile = SEntMan.GetComponent<ProjectileComponent>(pellet);
            var damage = projectile.Damage;
            var profile = SEntMan.GetComponent<DamageImpactProfileComponent>(pellet);
            var impact = profile.GetProjectileImpact(DamageImpact.ForProjectile(damage));
            if (pointBlank)
                impact = impact with { Context = DamageImpactContext.PointBlank };

            if (previousDamage > 0)
            {
                var injury = new DamageSpecifier();
                injury.DamageDict["Piercing"] = previousDamage;
                health.TryApplyPartDamage(body, hand, injury, tool: pellet, impact: impact);
            }

            var pelletsPerShell = SEntMan.GetComponent<ProjectileSpreadComponent>(pellet).Count;
            for (var i = 1; i <= expectedShells * pelletsPerShell; i++)
            {
                health.TryApplyPartDamage(body, hand, damage, tool: pellet, impact: impact);
                if (medical.TryGetBodyPart(body, key, out _))
                    continue;

                Assert.That((i - 1) / pelletsPerShell + 1, Is.EqualTo(expectedShells));
                return;
            }

            Assert.Fail("The hand was still attached after the expected shell count.");
        });
    }

    [Test]
    public async Task XenosAndBulletsReduceOnlySeveranceAndDoNotStack()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var queen = SSpawnAtPosition("CMXenoQueen", map.GridCoords);
            var bullet = SSpawnAtPosition("RMCBaseBullet", map.GridCoords);
            Assert.That(SEntMan.GetComponent<XenoMeleeSeverComponent>(queen).Chance, Is.GreaterThan(0f).And.LessThan(1f)); // RuMC edit

            var health = Server.System<SharedBodyPartHealthSystem>();
            var medical = Server.System<CMUMedicalBodyIndexSystem>();
            var damage = new DamageSpecifier();
            damage.DamageDict["Slash"] = 20;
            foreach (var (xenoAttack, bulletAttack) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                var impact = bulletAttack ? DamageImpact.Projectile : DamageImpact.MeleeSlash;
                var baseline = DamageImpactSeverance.Calculate(damage, impact);
                var body = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                var key = new CMUMedicalBodyPartKey(BodyPartType.Hand, BodyPartSymmetry.Left);
                Assert.That(medical.TryGetBodyPart(body, key, out var hand), Is.True);
                var part = SEntMan.GetComponent<BodyPartHealthComponent>(hand);
                var previous = part.Current;
                Assert.That(health.TryApplyPartDamage(body, hand, damage, origin: xenoAttack ? queen : null,
                    tool: bulletAttack ? bullet : null, impact: impact), Is.True);
                Assert.That(previous - part.Current, Is.EqualTo(FixedPoint2.New(20)));
                Assert.That(part.SeveranceDamage, Is.EqualTo(xenoAttack || bulletAttack ? baseline * 0.4f : baseline));
            }
        });
    }
}

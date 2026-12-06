using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Medical.Injuries.Wounds;
using Content.Shared._RMC14.Medical.Wounds;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.CMU14.Medical.Injuries.Wounds;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Medical;

public sealed class CMUExtremityGunshotHealingTest : GameTest
{
    [TestCase(BodyPartType.Hand, 4f)]
    [TestCase(BodyPartType.Foot, 3.99f)]
    [TestCase(BodyPartType.Hand, 0.01f)]
    public async Task GeneralHealingClearsEvenAShotTooSmallToCreateAWound(BodyPartType site, float amount)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var human = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var bullet = SSpawnAtPosition("BulletRifle10x24mm", map.GridCoords);
            var damage = Server.System<DamageableSystem>();
            var applied = Hit(human, site, "Piercing", amount, bullet);
            var part = InjuredPart(human, site);
            var health = SEntMan.GetComponent<BodyPartHealthComponent>(part);
            Assert.That(SEntMan.HasComponent<BodyPartWoundComponent>(part), Is.False);
            Assert.That(health.Max - health.Current, Is.EqualTo(FixedPoint2.New(amount)));
            damage.TryChangeDamage(human, -applied);
            Assert.That(health.Current, Is.EqualTo(health.Max));
            Assert.That(damage.GetTotalDamage(human), Is.EqualTo(FixedPoint2.Zero));

            Hit(human, site, "Piercing", 3, null);
            damage.TryChangeDamage(human, new DamageSpecifier { DamageDict = { ["Piercing"] = -1 } });
            var ordinary = SEntMan.GetComponent<BodyPartHealthComponent>(InjuredPart(human, site));
            Assert.That(ordinary.Max - ordinary.Current, Is.EqualTo(FixedPoint2.New(2)));
        });
    }

    [Test]
    public async Task MixedHitsShareTreatmentAccordingToTheirRemainingDamage()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var human = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var bullet = SSpawnAtPosition("BulletRifle10x24mm", map.GridCoords);
            Hit(human, BodyPartType.Hand, "Piercing", 4, bullet);
            Hit(human, BodyPartType.Hand, "Piercing", 3, null);
            var part = InjuredPart(human, BodyPartType.Hand);
            var health = SEntMan.GetComponent<BodyPartHealthComponent>(part);
            var treatment = Server.System<SharedBodyPartHealthSystem>();
            var damage = Server.System<DamageableSystem>();
            treatment.HealPartDamage(human, part, "Brute", FixedPoint2.New(3.5f));
            Assert.That(health.Max - health.Current, Is.EqualTo(FixedPoint2.New(3.5f)));
            Assert.That(damage.GetTotalDamage(human), Is.EqualTo(FixedPoint2.New(2.5f)));
            damage.TryChangeDamage(human, new DamageSpecifier { DamageDict = { ["Piercing"] = FixedPoint2.New(-2.5f) } });
            Assert.That(health.Current, Is.EqualTo(health.Max));
            Assert.That(treatment.GetOutstandingBodyDamage(part), Is.EqualTo(FixedPoint2.Zero));
        });
    }

    [Test]
    public async Task FieldTreatmentAndWoundRecoverySpendOnlyTheInjuredHandsShare()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var human = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var bullet = SSpawnAtPosition("BulletRifle10x24mm", map.GridCoords);
            var line = SSpawnAtPosition("CMSurgicalLine", map.GridCoords);
            Hit(human, BodyPartType.Torso, "Piercing", 3, null);
            Hit(human, BodyPartType.Hand, "Piercing", 40, bullet);
            var part = InjuredPart(human, BodyPartType.Hand);
            var health = SEntMan.GetComponent<BodyPartHealthComponent>(part);
            var wounds = Server.System<CMUWoundsSystem>();
            Assert.That(wounds.TryApplyTreaterDamage(human, human, line, "Brute", -10, part), Is.True);
            Assert.That(health.Max - health.Current, Is.EqualTo(FixedPoint2.New(30)));
            Assert.That(Server.System<SharedBodyPartHealthSystem>().GetOutstandingBodyDamage(part), Is.EqualTo(FixedPoint2.New(15)));

            wounds.CryogenicallyHealWounds(human, WoundType.Brute, 40);
            Assert.That(SEntMan.HasComponent<BodyPartWoundComponent>(part), Is.False);
            Assert.That(health.Current, Is.EqualTo(health.Max));
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(human), Is.EqualTo(FixedPoint2.New(3)));
        });
    }

    [Test]
    public async Task ProstheticCableRepairsRestoreTheLocalInjuryAndItsShareOfBodyDamage()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var human = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var cable = SSpawnAtPosition("RMCCableCoil", map.GridCoords);
            var bullet = SSpawnAtPosition("RMCBaseBullet", map.GridCoords);
            foreach (var (part, anatomy) in Server.System<CMUMedicalBodyIndexSystem>().GetBodyParts(human))
            {
                if (anatomy.PartType == BodyPartType.Foot)
                    SEntMan.EnsureComponent<CMURoboticLimbComponent>(part);
            }
            Hit(human, BodyPartType.Foot, "Heat", 30, bullet);
            var foot = InjuredPart(human, BodyPartType.Foot);
            var health = SEntMan.GetComponent<BodyPartHealthComponent>(foot);
            var robotic = SEntMan.GetComponent<CMURoboticLimbComponent>(foot);
            for (var i = 1; i <= 2; i++)
            {
                var repair = new CMURoboticLimbRepairDoAfterEvent
                    { Part = SEntMan.GetNetEntity(foot), RepairKind = CMURoboticLimbRepairKind.Burn };
                repair.DoAfter = new DoAfter(0, new DoAfterArgs(SEntMan, human, TimeSpan.Zero,
                    repair, human, human, cable), SGameTiming.CurTime);
                SEntMan.EventBus.RaiseLocalEvent(human, repair);
                var remaining = FixedPoint2.New(30 - 15 * i);
                Assert.That(robotic.BurnDamage, Is.EqualTo(remaining));
                Assert.That(health.Max - health.Current, Is.EqualTo(remaining));
                Assert.That(Server.System<DamageableSystem>().GetTotalDamage(human), Is.EqualTo(remaining * 0.5f));
            }
        });
    }

    private DamageSpecifier Hit(EntityUid human, BodyPartType site, string type, float amount, EntityUid? bullet)
    {
        Server.System<SharedHitLocationSystem>().SetForcedHit(human, site);
        var damage = new DamageSpecifier { DamageDict = { [type] = FixedPoint2.New(amount) } };
        return Server.System<DamageableSystem>().TryChangeDamage(human, damage, tool: bullet,
            impact: bullet != null ? DamageImpact.ForProjectile(damage) : DamageImpact.Generic)!;
    }

    private EntityUid InjuredPart(EntityUid human, BodyPartType site)
    {
        var health = Server.System<SharedBodyPartHealthSystem>();
        return Server.System<CMUMedicalBodyIndexSystem>().GetBodyParts(human)
            .Single(part => part.Comp.PartType == site && health.GetOutstandingBodyDamage(part.Owner) > 0).Owner;
    }
}

using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Xenonids.Fling;
using Content.Shared._RMC14.Xenonids.Rage;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Melee;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUBerserkerRageTest : GameTest
{
    [Test]
    public async Task HitsBetweenStacksHealWithoutDelayingTheNextGain()
    {
        var map = await Pair.CreateTestMap();
        EntityUid berserker = default;
        FixedPoint2 damageBeforeInterveningHit = default;

        void Slash()
        {
            var marine = SEntMan.SpawnEntity("CMMobHuman", SComp<TransformComponent>(berserker).Coordinates);
            var melee = Server.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(berserker, out var weapon, out var comp), Is.True);
            Assert.That(melee.AttemptLightAttack(berserker, weapon, comp, marine, requireCombatMode: false), Is.True);
        }

        await Server.WaitAssertion(() =>
        {
            berserker = SEntMan.SpawnEntity("RMCXenoRavagerBerserker", map.GridCoords);
            Server.System<DamageableSystem>().TryChangeDamage(berserker,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 200 } }, ignoreResistances: true);
            Slash();
            Assert.That(Server.System<XenoRageSystem>().GetRage(berserker), Is.EqualTo(1));
        });

        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Slash();
            Assert.That(Server.System<XenoRageSystem>().GetRage(berserker), Is.EqualTo(2));
        });

        // With rage speeding up slashes, the next attack can land during the stack cooldown.
        await Pair.RunSeconds(0.8f);
        await Server.WaitAssertion(() =>
        {
            damageBeforeInterveningHit = Server.System<DamageableSystem>().GetTotalDamage(berserker);
            Slash();
            Assert.That(Server.System<XenoRageSystem>().GetRage(berserker), Is.EqualTo(2));
        });

        await Pair.RunSeconds(0.7f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(berserker).Float(),
                Is.LessThan(damageBeforeInterveningHit.Float()), "The intervening slash should still heal.");
            Slash();
            Assert.That(Server.System<XenoRageSystem>().GetRage(berserker), Is.EqualTo(3));
        });
    }

    [TestCase(2, false)]
    [TestCase(3, true)]
    public async Task ClotheslineHealsAccordingToCurrentRage(int stacks, bool bonusHeal)
    {
        var map = await Pair.CreateTestMap();
        EntityUid berserker = default;
        FixedPoint2 expectedDamage = default;
        await Server.WaitAssertion(() =>
        {
            berserker = SEntMan.SpawnEntity("RMCXenoRavagerBerserker", map.GridCoords);
            var marine = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var damage = Server.System<DamageableSystem>();
            damage.TryChangeDamage(berserker,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 300 } }, ignoreResistances: true);
            Server.System<XenoRageSystem>().IncrementRage(berserker, stacks);
            var fling = SComp<XenoFlingComponent>(berserker);
            expectedDamage = damage.GetTotalDamage(berserker) - fling.HealAmount;
            if (bonusHeal)
                expectedDamage -= fling.EnragedHealAmount;

            var action = new XenoFlingActionEvent { Target = marine };
            SEntMan.EventBus.RaiseLocalEvent(berserker, action);
            Assert.That(action.Handled, Is.True);
        });

        await Pair.RunSeconds(0.2f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(berserker), Is.EqualTo(expectedDamage)));
    }
}

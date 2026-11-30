#pragma warning disable RA0002 // Set melee reach to exercise the validated contact path.

using System.Numerics;
using Content.Server.CMU14.Fob;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Stunnable;
using Content.Shared.Tag;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Fob;

public sealed partial class CMUFobDefenseTest
{
    [Test]
    public async Task NeomorphClawContactDischargesAtItsValidatedMeleeReach()
    {
        await SetupGuns(ammo: 0);
        var fence = await DeployEquipment("CMUFobFence", new Vector2(0, 3));
        await Server.WaitAssertion(() => Assert.That(Reserve.TryActivate(_network), Is.True));
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(fence).Coordinates;
            var attacker = SEntMan.SpawnAtPosition("CMU14XenoNeomorph", position.Offset(new Vector2(2.4f, 0)));
            var claws = SEntMan.GetComponent<MeleeWeaponComponent>(attacker);
            // Exercise a valid extended-reach attack outside the proximity fallback for anonymous damage.
            claws.Range = 3;
            var melee = Server.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.AttemptLightAttack(attacker, attacker, claws, fence, requireCombatMode: false), Is.True);
            Assert.That(Damage.GetTotalDamage(fence.Owner), Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(Damage.GetTotalDamage(attacker), Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(SEntMan.HasComponent<StunnedComponent>(attacker), Is.True);
        });
    }

    [Test]
    public async Task WeldingADeployedFenceRepairsOneSectionAndIncomingDamageInterrupts()
    {
        await SetupGuns(ammo: 0);
        var fence = await DeployEquipment("CMUFobFence", new Vector2(0, 3));
        var coords = SEntMan.GetComponent<TransformComponent>(fence).Coordinates;
        var welder = ToServer(await PlaceInHands("RMCWelderAdmin", enableToggleable: false));
        await Server.WaitAssertion(() =>
        {
            Server.System<TagSystem>().RemoveTag(SPlayer, "InstantDoAfters");
            Hurt(fence, 100);
            Assert.That(Equipment.TryStartWork(fence, SPlayer, welder), Is.False, "A cold welder cannot mend mesh.");
            Assert.That(ItemToggleSys.TryActivate((welder, null), SPlayer), Is.True);
        });

        await Interact(fence.Owner, coords, awaitDoAfters: false);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DoAfterSys.IsRunning(fence.Comp.Work), Is.True);
            Assert.That(Equipment.TryStartWork(fence, SPlayer, welder), Is.False, "Only one repair may run per section.");
            Hurt(fence, 1);
        });
        await RunSeconds(4.2f);
        await Server.WaitAssertion(() => Assert.That(Damage.GetTotalDamage(fence.Owner), Is.EqualTo(FixedPoint2.New(101))));

        await Interact(fence.Owner, coords);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage.GetTotalDamage(fence.Owner), Is.EqualTo(FixedPoint2.New(41)));
            Assert.That(fence.Comp.Deployed, Is.True);
        });
    }

    [TestCase("CMMobHuman")]
    [TestCase("CMXenoDrone")]
    public async Task PoweredFenceStunsMeleeAttackersAndRespectsCooldownAndPower(string prototype)
    {
        await SetupGuns(ammo: 0);
        var fence = await DeployEquipment("CMUFobFence", new Vector2(0, 3));
        NetCoordinates attackerCoords = default;
        await Server.WaitPost(() => attackerCoords = SEntMan.GetNetCoordinates(
            SEntMan.GetComponent<TransformComponent>(fence).Coordinates.Offset(Vector2.UnitX)));
        await SetTile(Plating, attackerCoords);
        EntityUid attacker = default;
        FixedPoint2 ShockDamage() => Damage.GetAllDamage(attacker).DamageDict.GetValueOrDefault("Shock");
        FixedPoint2 shocked = default;
        var hit = new DamageSpecifier { DamageDict = new() { ["Blunt"] = 1 } };
        var blocker = Server.System<ActionBlockerSystem>();
        var session = ServerSession!;
        var original = session.AttachedEntity;
        try
        {
            await Server.WaitAssertion(() =>
            {
                var secondGun = SEntMan.GetComponent<CMUFobGunMountComponent>(_secondMount).Gun!.Value;
                SetAmmo(Magazine(secondGun), 0);
                attacker = SEntMan.SpawnAtPosition(prototype, SEntMan.GetCoordinates(attackerCoords));
                Server.PlayerMan.SetAttachedEntity(session, attacker);
                Assert.That(blocker.CanMove(attacker), Is.True);
                Damage.TryChangeDamage(fence, hit, origin: attacker);
                Assert.That(ShockDamage(), Is.EqualTo(FixedPoint2.Zero));
                Assert.That(SEntMan.HasComponent<StunnedComponent>(attacker), Is.False);
                Assert.That(Reserve.TryActivate(_network), Is.True);
            });
            await RunSeconds(1);
            await Server.WaitAssertion(() =>
            {
                Damage.TryChangeDamage(fence, hit, origin: attacker);
                shocked = ShockDamage();
                Assert.That(shocked, Is.GreaterThan(FixedPoint2.Zero), "Powered fences must hurt humans and xenos.");
                Assert.That(SEntMan.HasComponent<StunnedComponent>(attacker), Is.True);
                Assert.That(blocker.CanMove(attacker), Is.False, "The shock must actually prevent movement.");
                Damage.TryChangeDamage(fence, hit, origin: attacker);
                Assert.That(ShockDamage(), Is.EqualTo(shocked), "Repeated hits share the fence cooldown.");
            });
            await RunSeconds(1.2f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(blocker.CanMove(attacker), Is.True, "The brief stun must expire before another shock is available.");
                Damage.TryChangeDamage(fence, hit, origin: attacker);
                Assert.That(ShockDamage(), Is.EqualTo(shocked));
                Assert.That(SEntMan.HasComponent<StunnedComponent>(attacker), Is.False, "Cooldown blocks another stun too.");
            });
            await RunSeconds(1);
            await Server.WaitAssertion(() =>
            {
                Damage.TryChangeDamage(fence, hit, origin: attacker);
                Assert.That(ShockDamage(), Is.GreaterThan(shocked));
                Assert.That(blocker.CanMove(attacker), Is.False);
                shocked = ShockDamage();
                Assert.That(Reserve.TryDeactivate(_network), Is.True);
            });
            await RunSeconds(2.2f);
            await Server.WaitAssertion(() =>
            {
                Damage.TryChangeDamage(fence, hit, origin: attacker);
                Assert.That(ShockDamage(), Is.EqualTo(shocked), "Power loss must disable shocks after cooldown expires.");
                Assert.That(blocker.CanMove(attacker), Is.True);
                Assert.That(SEntMan.HasComponent<StunnedComponent>(attacker), Is.False);

                var expiredSource = SEntMan.SpawnEntity(null, SEntMan.GetComponent<TransformComponent>(fence).Coordinates);
                SEntMan.DeleteEntity(expiredSource);
                var before = Damage.GetTotalDamage(fence.Owner);
                Damage.TryChangeDamage(fence, hit, origin: expiredSource);
                Assert.That(Damage.GetTotalDamage(fence.Owner), Is.GreaterThan(before),
                    "An explosion whose source was deleted must still damage the fence without resolving the dead source.");
            });
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, original));
        }
    }
}

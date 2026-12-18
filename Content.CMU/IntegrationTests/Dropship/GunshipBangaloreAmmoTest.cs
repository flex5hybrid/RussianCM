using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Dropship.AttachmentPoint;
using Content.Shared._RMC14.Dropship.Weapon;
using Content.Shared._RMC14.Explosion;
using Content.Shared._RMC14.Weapons.Ranged;
using Content.Shared.Buckle;
using Content.Shared.CMU14.Dropship.TacticalLand;
using Content.Shared.CombatMode;
using Content.Shared.Trigger.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Dropship;

[TestFixture]
public sealed class GunshipBangaloreAmmoTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    // These boxes are ground-only, and a pilot can only fire while hovering, so a hovering pilot is refused.
    [TestCase("CMUDropshipAttachmentAmmoBangalore")]
    [TestCase("CMUDropshipAttachmentAmmoRocketMiniMikeGunship")]
    public async Task HoveringPilotCannotFireGroundOnlyMunitionBox(string ammoId)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var grid = map.GridCoords.EntityId;
            SEntMan.EnsureComponent<DropshipComponent>(grid);
            SEntMan.EnsureComponent<DropshipTacticalHoverComponent>(grid);
            var pilot = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var seat = SEntMan.SpawnEntity("RMCSeatArmored", map.GridCoords);
            Assert.That(Server.System<SharedBuckleSystem>().TryBuckle(pilot, pilot, seat), Is.True);
            SEntMan.EnsureComponent<GunshipPilotSeatComponent>(seat).Pilot = pilot;
            var hud = SEntMan.EnsureComponent<GunshipPilotHudComponent>(pilot);
            hud.Dropship = grid;
            hud.FlightControlsAvailable = true;
            Server.System<SharedCombatModeSystem>().SetInCombatMode(pilot, true);

            var point = SEntMan.SpawnEntity("CMNormandyDirectFireAttachPoint", map.GridCoords);
            var weaponPoint = SEntMan.GetComponent<DropshipWeaponPointComponent>(point);
            var containers = Server.System<SharedContainerSystem>();
            var weaponSlot = containers.EnsureContainer<ContainerSlot>(point, weaponPoint.WeaponContainerSlotId);
            var ammoSlot = containers.EnsureContainer<ContainerSlot>(point, weaponPoint.AmmoContainerSlotId);
            var weapon = SEntMan.SpawnEntity("CMUDropshipAttachmentM4332FlareLauncher", map.GridCoords);
            var ammo = SEntMan.SpawnEntity(ammoId, map.GridCoords);
            Assert.That(containers.Insert(weapon, weaponSlot), Is.True);
            Assert.That(containers.Insert(ammo, ammoSlot), Is.True);
            var remote = SEntMan.EnsureComponent<RemoteWeaponOperatorComponent>(pilot);
            remote.Platform = grid;
            remote.SelectedWeapon = weapon;

            var guns = Server.System<SharedGunSystem>();
            Assert.That(guns.TryGetGun(pilot, out var gun), Is.True);
            Assert.That(gun.Owner, Is.EqualTo(weapon));
            var target = map.GridCoords.Offset(new Vector2(0, 10));
            Assert.That(SEntMan.GetComponent<DropshipAmmoComponent>(ammo).AirborneCompatible, Is.False);
            var rounds = SEntMan.GetComponent<DropshipAmmoComponent>(ammo).Rounds;
            Assert.That(rounds, Is.GreaterThan(0));
            guns.SetNextFire(gun, SGameTiming.CurTime);
            Assert.That(guns.AttemptShoot(gun, pilot, target), Is.Null.Or.Empty);
            Assert.That(SEntMan.GetComponent<DropshipAmmoComponent>(ammo).Rounds, Is.EqualTo(rounds),
                "A refused ground-only box must keep all of its rounds.");
        });
    }

    [TestCase("AU14Bangalore")]
    [TestCase("CMUDropshipBangaloreProjectile")]
    public async Task DetonationEmitsAllShrapnel(string prototype)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var charge = SEntMan.SpawnEntity(prototype, map.GridCoords);
            Server.System<TriggerSystem>().Trigger(charge);
            var fragments = SEntMan.EntityQueryEnumerator<ProjectileLimitHitsComponent>();
            var count = 0;
            while (fragments.MoveNext(out _, out var fragment))
            {
                if (fragment.OriginEntityId == charge.Id)
                    count++;
            }
            Assert.That(count, Is.EqualTo(20));
        });
    }
}

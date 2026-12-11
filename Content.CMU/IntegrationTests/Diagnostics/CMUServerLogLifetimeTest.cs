using Content.Server._RMC14.Xenonids.Watch;
using Content.Shared._RMC14.Xenonids.Eye;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Watch;
using Content.Shared._RMC14.Armor.Magnetic;
using Content.Shared._RMC14.Scoping;
using Content.Shared.Storage;
using Robust.Shared.Containers;
using Content.Shared._RMC14.Weapons.Ranged.Homing;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Yautja;
using Content.Shared.CMU14.Yautja;
using Content.Shared._RMC14.MotionDetector;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared.Interaction.Events;
using Content.Shared._RMC14.Targeting;
using Content.Shared._RMC14.Tracker;
using Content.Shared._RMC14.Tracker.Xeno;
using Content.Shared._RMC14.Weapons.Ranged.Stacks;
using Content.Shared._RMC14.Weapons.Ranged.AimedShot;
using Content.Shared._RMC14.Xenonids.Construction.Nest;
using Content.Shared._RMC14.Xenonids.Doom;
using Content.Shared.Actions;
using Content.Shared._RMC14.Weapons.Ranged.SmartGun;
using Content.Shared.CMU14.Blackfoot;
using Content.Shared.CMU14.Casino;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Light.Components;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Throwing;
using System.Numerics;
using Robust.Shared.Timing;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Diagnostics;

[TestFixture]
public sealed class CMUServerLogLifetimeTest : GameTest
{
    [Test]
    public async Task RemovingUnsynchronizedPointLightPreservesEntity()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var lighter = SEntMan.SpawnAtPosition("Lighter", map.GridCoords);
            var light = SEntMan.GetComponent<Robust.Server.GameObjects.PointLightComponent>(lighter);
            Assert.That(light.NetSyncEnabled, Is.False);
            SEntMan.RemoveComponent(lighter, light);
            Assert.That(SEntMan.HasComponent<Robust.Server.GameObjects.PointLightComponent>(lighter), Is.False);
            Assert.That(SEntMan.EntityExists(lighter), Is.True);
        });
    }

    [Test]
    public async Task DeletedSmartgunActionCanBeRegranted()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.SpawnAtPosition("RMCSmartGunPMC", map.GridCoords);
            var actions = Server.System<ActionContainerSystem>();
            SEntMan.EventBus.RaiseLocalEvent(gun, new GetItemActionsEvent(actions, gun, gun));
            var assist = SEntMan.GetComponent<GunAimAssistComponent>(gun);
            var action = assist.Action!.Value;
            SEntMan.DeleteEntity(action);
            Assert.That(assist.Action, Is.Null);
            SEntMan.GetComponentState(SEntMan.EventBus, assist, null, GameTick.Zero);
            SEntMan.EventBus.RaiseLocalEvent(gun, new GetItemActionsEvent(actions, gun, gun));
            Assert.That(SEntMan.EntityExists(assist.Action), Is.True);
        });
    }

    [Test]
    public async Task DeletedOwnerAndWalkerReferencesCanBeSerializedBeforeTheNextTick()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var machine = SEntMan.SpawnAtPosition("CMUSlotMachinePrivate", map.GridCoords);
            var actor = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var slot = SEntMan.GetComponent<CMUSlotMachineComponent>(machine);
            var walker = SEntMan.EnsureComponent<CMUPathogenWalkerComponent>(machine);
            slot.Owner = actor;
            walker.Hive = actor;
            walker.MarkerItem = actor;
            SEntMan.DeleteEntity(actor);

            SEntMan.GetComponentState(SEntMan.EventBus, slot, null, GameTick.Zero);
            SEntMan.GetComponentState(SEntMan.EventBus, walker, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task QueenEyeReleasesDeletedWatchTarget()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var queen = SEntMan.SpawnAtPosition("CMXenoQueen", map.GridCoords);
            var target = SEntMan.SpawnAtPosition("CMXenoDrone", map.GridCoords);
            var hive = SEntMan.SpawnAtPosition("CMXenoHive", map.GridCoords);
            var eye = SEntMan.SpawnAtPosition("RMCQueenEye", map.GridCoords);
#pragma warning disable RA0002 // Set up the existing queen eye before switching the camera.
            SEntMan.GetComponent<QueenEyeActionComponent>(queen).Eye = eye;
            SEntMan.GetComponent<QueenEyeComponent>(eye).Queen = queen;
#pragma warning restore RA0002
            var hives = Server.System<SharedXenoHiveSystem>();
            hives.SetHive(queen, hive);
            hives.SetHive(target, hive);
            var session = ServerSession!;
            var original = session.AttachedEntity;
            try
            {
                Server.PlayerMan.SetAttachedEntity(session, queen);
                var watch = Server.System<XenoWatchSystem>();
                watch.Watch(queen, target);
                Assert.That(watch.TryGetWatched(eye, out var mirrored), Is.True);
                Assert.That(mirrored, Is.EqualTo(target));

                SEntMan.DeleteEntity(target);
                Assert.That(watch.TryGetWatched(queen, out _), Is.False);
                Assert.That(watch.TryGetWatched(eye, out _), Is.False);
                Assert.That(SEntMan.GetComponent<EyeComponent>(queen).Target, Is.EqualTo(eye));
            }
            finally
            {
                Server.PlayerMan.SetAttachedEntity(session, original);
            }
        });
    }

    [Test]
    public async Task LooseNightVisionScopeShowsAttachPrompt()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var scope = SEntMan.SpawnAtPosition("CMUAttachmentNightVisionScope", map.GridCoords);
            var marine = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var component = SEntMan.GetComponent<ScopeComponent>(scope);
            Assert.That(Server.System<SharedScopeSystem>().StartScoping((scope, component), marine), Is.Null);
            Assert.That(SEntMan.HasComponent<ScopingComponent>(marine), Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DeletingEitherEndOfSlingUnlinksTheSurvivor(bool deletePouch)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var pouch = SEntMan.SpawnAtPosition("RMCPouchSling", map.GridCoords);
            var item = SEntMan.SpawnAtPosition("Crowbar", map.GridCoords);
            var containers = Server.System<SharedContainerSystem>();
            var storage = SEntMan.GetComponent<StorageComponent>(pouch).Container;
            Assert.That(containers.Insert(item, storage, force: true), Is.True);
            Assert.That(containers.Remove(item, storage, force: true), Is.True);
            Assert.That(SEntMan.GetComponent<RMCSlingPouchItemComponent>(item).Pouch, Is.EqualTo(pouch));
            if (deletePouch)
            {
                SEntMan.DeleteEntity(pouch);
                Assert.That(SEntMan.HasComponent<RMCSlingPouchItemComponent>(item), Is.False);
                Assert.That(SEntMan.HasComponent<RMCMagneticItemComponent>(item), Is.False);
            }
            else
            {
                SEntMan.DeleteEntity(item);
                Assert.That(SEntMan.GetComponent<RMCSlingPouchComponent>(pouch).Item, Is.Null);
            }
        });
    }

    [Test]
    public async Task HomingSnapshotSurvivesTargetDeletionBetweenTicks()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var projectile = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var target = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var homing = SEntMan.EnsureComponent<HomingProjectileComponent>(projectile);
            homing.Target = target;
            var state = ReadState();
            Assert.That(state.Target, Is.EqualTo(SEntMan.GetNetEntity(target)));
            Assert.That(state.ProjectileSpeed, Is.EqualTo(homing.ProjectileSpeed));

            SEntMan.DeleteEntity(target);
            Assert.That(ReadState().Target, Is.EqualTo(NetEntity.Invalid));

            CMUHomingProjectileState ReadState() =>
                (CMUHomingProjectileState) SEntMan.GetComponentState(SEntMan.EventBus, homing, null, GameTick.Zero)!;
        });
    }

    [Test]
    public async Task TrapKeepsItsCaptiveWhenTheHunterIsDeleted()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hunter = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<YautjaComponent>(hunter);
            var target = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var trap = SEntMan.SpawnAtPosition("CMUYautjaHuntingTrap", map.GridCoords);
            var component = SEntMan.GetComponent<YautjaTrapComponent>(trap);
            var traps = Server.System<YautjaTrapSystem>();
            Assert.That(traps.TryArmTrap((trap, component), hunter), Is.True);
            Assert.That(traps.TryTriggerTrap((trap, component), target), Is.True);

            SEntMan.DeleteEntity(hunter);
            Assert.That(component.TrapOwner, Is.Null);
            Assert.That(component.TrappedMob, Is.EqualTo(target));
            SEntMan.GetComponentState(SEntMan.EventBus, component, null, GameTick.Zero);

            SEntMan.DeleteEntity(target);
            Assert.That(component.TrappedMob, Is.Null);
            SEntMan.GetComponentState(SEntMan.EventBus, component, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task MotionDetectorFollowsItsCurrentUserAcrossHandoffs()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var first = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var second = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var detector = SEntMan.SpawnAtPosition("RMCMotionDetector", map.GridCoords);
            var component = SEntMan.GetComponent<MotionDetectorComponent>(detector);
            var hands = Server.System<SharedHandsSystem>();
            foreach (var user in new[] { first, second })
            {
                Assert.That(hands.TryPickupAnyHand(user, detector), Is.True);
                SEntMan.EventBus.RaiseLocalEvent(detector, new UseInHandEvent(user));
                Assert.That(component.LastUser, Is.EqualTo(user));
                Assert.That(hands.TryDrop(user, detector), Is.True);
            }

            SEntMan.DeleteEntity(first);
            Assert.That(component.LastUser, Is.EqualTo(second));
            SEntMan.DeleteEntity(second);
            Assert.That(component.LastUser, Is.Null);
            SEntMan.GetComponentState(SEntMan.EventBus, component, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task SurvivingSquadCardRetainsItsOwnerRestriction()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var marine = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var card = SEntMan.SpawnAtPosition("CMIDCardPilotDropship", map.GridCoords);
            var hands = Server.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(marine, card), Is.True);
            SEntMan.EnsureComponent<SquadGrantAccessComponent>(marine).AccessLevels = [];
            Server.System<SquadSystem>().Update(0);
            Assert.That(SEntMan.GetComponent<IdCardOwnerComponent>(card).Id, Is.EqualTo(marine));
            Assert.That(hands.TryDrop(marine, card), Is.True);

            SEntMan.DeleteEntity(marine);
            var owner = SEntMan.GetComponent<IdCardOwnerComponent>(card);
            Assert.That(owner.Id, Is.EqualTo(EntityUid.Invalid));
            SEntMan.GetComponentState(SEntMan.EventBus, owner, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task DestroyedBlockingItemReleasesVirtualHandImmediately()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var blocker = SEntMan.SpawnAtPosition("Pen", map.GridCoords);
            var virtualItems = Server.System<SharedVirtualItemSystem>();
            Assert.That(virtualItems.TrySpawnVirtualItemInHand(blocker, user, out var item), Is.True);
            Assert.That(Server.System<SharedHandsSystem>().EnumerateHeld(user), Does.Contain(item!.Value));

            SEntMan.DeleteEntity(blocker);

            Assert.That(SEntMan.Deleted(item.Value), Is.True,
                "The fake hand item cannot survive until PVS with a deleted BlockingEntity.");
            Assert.That(Server.System<SharedHandsSystem>().EnumerateHeld(user), Does.Not.Contain(item.Value));
            Assert.That(virtualItems.TrySpawnVirtualItemInHand(blocker, user), Is.False);
        });
    }

    [Test]
    public async Task DeletedHitTargetPreservesGunBonusWithoutSerializingTheTarget()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.SpawnAtPosition("WeaponRifleXM88", map.GridCoords);
            var bullet = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var target = SEntMan.SpawnAtPosition("CMXenoDrone", map.GridCoords);
            var fired = new AmmoShotEvent { FiredProjectiles = new() { bullet } };
            SEntMan.EventBus.RaiseLocalEvent(gun, fired);
            var hit = new ProjectileHitEvent(new DamageSpecifier(), target);
            SEntMan.EventBus.RaiseLocalEvent(bullet, ref hit);
            var stacks = SEntMan.GetComponent<GunStacksActiveComponent>(gun);
            Assert.That(stacks.Hits, Is.EqualTo(1));
            Assert.That(stacks.LastHitEntity, Is.EqualTo(target));

            SEntMan.DeleteEntity(target);

            Assert.That(stacks.LastHitEntity, Is.Null);
            Assert.That(stacks.Hits, Is.EqualTo(1), "Deleting the target must not reset an earned hit bonus.");
            SEntMan.GetComponentState(SEntMan.EventBus, stacks, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task DeletedTrackerTargetIsReleasedBeforeThePeriodicRefresh()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var tracker = SEntMan.SpawnAtPosition("CMXenoDrone", map.GridCoords);
            var target = SEntMan.SpawnAtPosition("CMXenoDrone", map.GridCoords);
            SEntMan.EnsureComponent<RMCTrackableComponent>(target);
            var select = new LeaderTrackerSelectTargetEvent(SEntMan.GetNetEntity(target), "Queen");
            SEntMan.EventBus.RaiseLocalEvent(tracker, select);
            var component = SEntMan.GetComponent<HiveTrackerComponent>(tracker);
            Assert.That(component.Target, Is.EqualTo(target));

            SEntMan.DeleteEntity(target);

            Assert.That(component.Target, Is.Null);
            SEntMan.GetComponentState(SEntMan.EventBus, component, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task DeletedNestedVictimIsReleasedBeforeDeferredNestDeletion()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var victim = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var nest = SEntMan.SpawnAtPosition("XenoNest", map.GridCoords);
            var surface = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var surfaceComp = SEntMan.EnsureComponent<XenoNestSurfaceComponent>(surface);
            var component = SEntMan.GetComponent<XenoNestComponent>(nest);
#pragma warning disable RA0002 // Seed an active relationship, then exercise real entity teardown.
            component.Nested = victim;
            component.Surface = surface;
            surfaceComp.Nests[Direction.North] = nest;
            SEntMan.EnsureComponent<XenoNestedComponent>(victim).Nest = nest;
#pragma warning restore RA0002
            SEntMan.DeleteEntity(victim);

            Assert.That(component.Nested, Is.Null);
            Assert.That(surfaceComp.Nests.Values, Does.Not.Contain(nest));
            SEntMan.GetComponentState(SEntMan.EventBus, component, null, GameTick.Zero);
            SEntMan.GetComponentState(SEntMan.EventBus, surfaceComp, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task DestroyedBlackfootSupportReleasesBothEndsOfLinks()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var pad = SEntMan.SpawnAtPosition("CMUBlackfootLandingPad", map.GridCoords);
            var pump = SEntMan.SpawnAtPosition("CMUBlackfootFuelPump", map.GridCoords);
            var computer = SEntMan.SpawnAtPosition("CMUBlackfootFlightComputer", map.GridCoords);
            var padComp = SEntMan.GetComponent<BlackfootLandingPadComponent>(pad);
            var computerComp = SEntMan.GetComponent<BlackfootFlightComputerComponent>(computer);
            padComp.FuelPump = pump;
            padComp.Refueling = true;
            SEntMan.GetComponent<BlackfootFuelPumpComponent>(pump).LandingPad = pad;
            computerComp.LandingPad = pad;

            SEntMan.DeleteEntity(pump);
            Assert.That(padComp.FuelPump, Is.Null);
            Assert.That(padComp.Refueling, Is.False);
            SEntMan.GetComponentState(SEntMan.EventBus, padComp, null, GameTick.Zero);

            SEntMan.DeleteEntity(pad);
            Assert.That(computerComp.LandingPad, Is.Null);
            SEntMan.GetComponentState(SEntMan.EventBus, computerComp, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task DoomedGroundFlareBurnsOutAndCompletesComponentRemoval()
    {
        var map = await Pair.CreateTestMap();
        EntityUid flare = default;
        await Server.WaitPost(() =>
        {
            flare = SEntMan.SpawnAtPosition("CMFlare", map.GridCoords);
            SEntMan.EnsureComponent<LightDoomedComponent>(flare);
        });
        await RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<LightDoomedComponent>(flare), Is.False);
            Assert.That(SEntMan.GetComponent<ExpendableLightComponent>(flare).Activated, Is.False);
        });
    }

    [Test]
    public async Task DeletedThrowerIsClearedBeforeSerializationAndReassignedItemsKeepTheirOwner()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var throwing = Server.System<ThrowingSystem>();
            var thrownSystem = Server.System<ThrownItemSystem>();
            var first = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var second = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var item = SEntMan.SpawnAtPosition("Pen", map.GridCoords);
            var reassigned = SEntMan.SpawnAtPosition("Pen", map.GridCoords);
            Assert.That(throwing.TryThrow(item, Vector2.UnitX * 5, user: first, recoil: false), Is.True);
            Assert.That(throwing.TryThrow(reassigned, Vector2.UnitY * 5, user: first, recoil: false), Is.True);
            var thrown = SEntMan.GetComponent<ThrownItemComponent>(item);
            var moved = SEntMan.GetComponent<ThrownItemComponent>(reassigned);
            thrownSystem.SetThrower((reassigned, moved), second);

            SEntMan.DeleteEntity(first);
            Assert.That(thrown.Thrower, Is.Null);
            Assert.That(moved.Thrower, Is.EqualTo(second), "Deleting a previous thrower must not clear a later assignment.");
            SEntMan.GetComponentState(SEntMan.EventBus, thrown, null, GameTick.Zero);
            SEntMan.GetComponentState(SEntMan.EventBus, moved, null, GameTick.Zero);

            SEntMan.DeleteEntity(second);
            Assert.That(moved.Thrower, Is.Null);
            SEntMan.GetComponentState(SEntMan.EventBus, moved, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task DeletedUserCancelsTargetingAndReleasesTargets()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var targeting = SEntMan.System<SharedRMCTargetingSystem>();
            var equipment = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var user = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var target = SEntMan.SpawnAtPosition(null, map.GridCoords);
            targeting.Target(equipment, user, target, 30);

            SEntMan.DeleteEntity(user);

            Assert.That(SEntMan.HasComponent<TargetingComponent>(equipment), Is.False,
                "A targeting operation cannot retain its deleted user for network serialization or completion.");
            Assert.That(SEntMan.HasComponent<RMCTargetedComponent>(target), Is.False,
                "Cancelling the operation must also remove the target's laser marker.");
        });
    }

    [Test]
    public async Task DeletingAimedShotTargetsReleasesOnlyTheLostTarget()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var targeting = SEntMan.System<SharedRMCTargetingSystem>();
            var equipment = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var user = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var first = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var second = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var aimed = SEntMan.EnsureComponent<AimedShotComponent>(equipment);
            targeting.Target(equipment, user, first, 30);
            targeting.Target(equipment, user, second, 30);
#pragma warning disable RA0002 // Seed the aimed-shot state associated with these targeting operations.
            aimed.Targets.Add(first);
            aimed.Targets.Add(second);
            aimed.CurrentTarget = second;
#pragma warning restore RA0002

            SEntMan.DeleteEntity(first);
            Assert.That(aimed.Targets, Is.EqualTo(new[] { second }));
            Assert.That(aimed.CurrentTarget, Is.EqualTo(second));
            SEntMan.GetComponentState(SEntMan.EventBus, aimed, null, GameTick.Zero);

            SEntMan.DeleteEntity(second);
            Assert.That(aimed.Targets, Is.Empty);
            Assert.That(aimed.CurrentTarget, Is.Null);
            SEntMan.GetComponentState(SEntMan.EventBus, aimed, null, GameTick.Zero);
        });
    }

    [Test]
    public async Task DeletingOneLaserPreservesAnotherWithoutRetainingItsSource()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var targeting = SEntMan.System<SharedRMCTargetingSystem>();
            var removed = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var remaining = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var user = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var target = SEntMan.SpawnAtPosition(null, map.GridCoords);
            targeting.Target(removed, user, target, 30);
            targeting.Target(remaining, user, target, 30);
            targeting.Update(0.1f);

            SEntMan.DeleteEntity(removed);

            var marker = SEntMan.GetComponent<RMCTargetedComponent>(target);
            Assert.That(marker.TargetedBy, Is.EqualTo(new[] { remaining }));
            Assert.That(marker.AlphaMultipliers.Keys, Is.EqualTo(new[] { remaining }));
            SEntMan.GetComponentState(SEntMan.EventBus, marker, null, GameTick.Zero);

            SEntMan.DeleteEntity(target);
            Assert.That(SEntMan.HasComponent<TargetingComponent>(remaining), Is.False,
                "Deleting the last target must release the surviving targeting operation too.");
        });
    }

}

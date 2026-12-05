using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Dropship.AttachmentPoint;
using Content.Shared._RMC14.Dropship.Utility.Components;
using Content.Shared._RMC14.Dropship.Utility.Systems;
using Content.Shared._RMC14.Emplacements;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Weapons.Ranged.Battery;
using Content.Shared.CMU14.Dropship.AttachmentPoint;
using Content.Shared.CMU14.Emplacements;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.CombatMode;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.CMU14.Dropship;

[TestFixture]
public sealed class CMUGunshipDoorGunnerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestCase("RMCDropshipAttachmentDoorGun", 1)]
    [TestCase("CMUDropshipAttachmentDoorGunM2C", -1)]
    public async Task DoorGunnerActionsRestoreMountAndReuseActions(string prototype, int side)
    {
        var map = await Pair.CreateTestMap();
        EntityUid gun = default;
        EntityUid user = default;
        NetEntity hangOutNet = default;
        NetEntity hangBackNet = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 1; x <= 4; x++)
                maps.SetTile(map.Grid, new Vector2i(side * x, 0), map.Tile.Tile);

            var origin = new EntityCoordinates(map.Grid, 0.5f, 0.5f);
            var doorId = side > 0 ? "CMNormandyDoorSingleStarboard" : "CMNormandyDoorSinglePort";
            var door = SEntMan.SpawnAttachedTo(doorId, origin.Offset(new Vector2(side, 0)));
            Server.System<SharedDoorSystem>().SetBoltsDown((door, SEntMan.GetComponent<DoorBoltComponent>(door)), false);
            var point = SEntMan.SpawnAttachedTo("CMUGunshipHardpointAttachmentPoint", origin);
            var slotId = SEntMan.GetComponent<DropshipUtilityPointComponent>(point).UtilitySlotId;
            var containers = Server.System<SharedContainerSystem>();
            var box = SEntMan.SpawnAttachedTo(prototype, origin);
            Assert.That(containers.Insert(box, containers.EnsureContainer<ContainerSlot>(point, slotId)), Is.True);
            Assert.That(Server.System<SharedRMCEquipmentDeployerSystem>().TryDeploy(box, true), Is.True);
            gun = SEntMan.GetEntity(SEntMan.GetComponent<RMCEquipmentDeployerComponent>(box).DeployEntity!.Value);
            Assert.That(SEntMan.GetComponent<ActiveGunshipDoorGunnerComponent>(gun).HeldDoor, Is.EqualTo(door));
            user = SEntMan.SpawnAttachedTo("CMMobHuman", SEntMan.GetComponent<TransformComponent>(gun).Coordinates);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(user, user, gun), Is.True);

            var actions = SEntMan.GetComponent<GunshipDoorGunnerActionComponent>(gun);
            Assert.That(actions.HangOutActionEntity, Is.Not.Null);
            Assert.That(actions.HangBackActionEntity, Is.Not.Null);
            hangOutNet = SEntMan.GetNetEntity(actions.HangOutActionEntity!.Value);
            hangBackNet = SEntMan.GetNetEntity(actions.HangBackActionEntity!.Value);

            var buckle = SEntMan.System<SharedBuckleSystem>();
            var operatorBuckle = SEntMan.GetComponent<BuckleComponent>(user);
            Assert.That(operatorBuckle.BuckledTo, Is.EqualTo(gun));
            var xform = SEntMan.GetComponent<TransformComponent>(gun);
            var original = xform.Coordinates;
            var rotation = xform.LocalRotation;
            var hangOut = new GunshipDoorGunnerHangOutActionEvent { Performer = user };
            SEntMan.EventBus.RaiseLocalEvent(gun, hangOut);
            Assert.That(hangOut.Handled, Is.True);
            Assert.That(Vector2.Distance(xform.LocalRotation.ToWorldVec(), Vector2.UnitY), Is.LessThan(0.001f));
            Assert.That(Vector2.Distance(xform.LocalPosition, original.Position + new Vector2(side, 0)), Is.LessThan(0.001f));
            var hangBack = new GunshipDoorGunnerHangBackActionEvent { Performer = user };
            SEntMan.EventBus.RaiseLocalEvent(gun, hangBack);
            Assert.That(hangBack.Handled, Is.True);

            Assert.That(xform.Coordinates, Is.EqualTo(original));
            Assert.That(xform.LocalRotation, Is.EqualTo(rotation));
            var again = new GunshipDoorGunnerHangOutActionEvent { Performer = user };
            SEntMan.EventBus.RaiseLocalEvent(gun, again);
            Assert.That(again.Handled, Is.True);
            Assert.That(operatorBuckle.BuckledTo, Is.EqualTo(gun), "Hanging out must leave the operator buckled.");
            buckle.Unbuckle((user, operatorBuckle), null);
            Assert.That(operatorBuckle.BuckledTo, Is.Null);
            Assert.That(SEntMan.HasComponent<GunshipDoorGunnerHangingOutComponent>(gun), Is.False);
            Assert.That(xform.Coordinates, Is.EqualTo(original));
            Assert.That(xform.LocalRotation, Is.EqualTo(rotation));
            Assert.That(buckle.TryBuckle(user, user, gun), Is.True);
            Assert.That(actions.HangOutActionEntity, Is.EqualTo(SEntMan.GetEntity(hangOutNet)));
            Assert.That(actions.HangBackActionEntity, Is.EqualTo(SEntMan.GetEntity(hangBackNet)));
        });

        await Pair.RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            var contacts = Server.System<SharedPhysicsSystem>().GetContactingEntities(user);
            var names = new List<string>();
            foreach (var other in contacts)
                names.Add(SEntMan.GetComponent<MetaDataComponent>(other).EntityPrototype?.ID ?? other.ToString());
            Assert.That(SEntMan.GetComponent<BuckleComponent>(user).BuckledTo, Is.EqualTo(gun),
                $"The operator must remain seated. Contacts: {string.Join(", ", names)}");
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.EntityExists(CEntMan.GetEntity(hangOutNet)), Is.True);
            Assert.That(CEntMan.EntityExists(CEntMan.GetEntity(hangBackNet)), Is.True);
        });
    }

    [Test]
    public async Task SeatedOperatorRequiresCombatModeAndLosesControlOnDismount()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.SpawnEntity("CMUM2CDoorGunDropship", map.GridCoords);
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var aim = SEntMan.System<CMUDoorGunAimSystem>();
            var buckle = SEntMan.System<SharedBuckleSystem>();
            var transforms = SEntMan.System<SharedTransformSystem>();
            var combat = SEntMan.System<SharedCombatModeSystem>();
            combat.SetInCombatMode(user, false);
            Assert.That(aim.TryGetMount(user, out _, out _), Is.False);
            Assert.That(buckle.TryBuckle(user, user, gun), Is.True);
            Assert.That(combat.IsInCombatMode(user), Is.False);
            Assert.That(aim.TryGetMount(user, out _, out _), Is.False);
            combat.SetInCombatMode(user, true);
            Assert.That(aim.TryGetMount(user, out var controlled, out _), Is.True);
            Assert.That(controlled, Is.EqualTo(gun));

            var position = transforms.GetWorldPosition(gun);
            var forward = transforms.GetWorldRotation(gun).ToWorldVec();
            Assert.That(aim.TryGetAimOffset(gun, new EntityCoordinates(map.MapUid, position + forward * 5), out _), Is.True);
            Assert.That(aim.TryGetAimOffset(gun, new EntityCoordinates(map.MapUid, position - forward * 5), out _), Is.False);
            combat.SetInCombatMode(user, false);
            Assert.That(aim.TryGetMount(user, out _, out _), Is.False);
            combat.SetInCombatMode(user, true);
            buckle.Unbuckle(user, user);
            Assert.That(aim.TryGetMount(user, out _, out _), Is.False);
        });
    }

    [Test]
    public async Task HeldDoorRejectsClosingOnServerAndClientUntilReleased()
    {
        var map = await Pair.CreateTestMap();
        EntityUid door = default;
        NetEntity doorNet = default;
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            door = SEntMan.SpawnEntity(null, map.GridCoords);
            var held = SEntMan.AddComponent<GunshipDoorGunnerHeldOpenComponent>(door);
            held.HeldOpen = true;
            SEntMan.Dirty(door, held);
            doorNet = SEntMan.GetNetEntity(door);
            AssertClosingCancelled(SEntMan, door, true);
        });

        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() => AssertClosingCancelled(CEntMan, CEntMan.GetEntity(doorNet), true));

        await Server.WaitAssertion(() =>
        {
            var held = SEntMan.GetComponent<GunshipDoorGunnerHeldOpenComponent>(door);
            held.HeldOpen = false;
            SEntMan.Dirty(door, held);
            AssertClosingCancelled(SEntMan, door, false);
        });

        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() => AssertClosingCancelled(CEntMan, CEntMan.GetEntity(doorNet), false));
    }

    private static void AssertClosingCancelled(IEntityManager entities, EntityUid door, bool expected)
    {
        var closing = new BeforeDoorClosedEvent(false);
        entities.EventBus.RaiseLocalEvent(door, closing);
        Assert.That(closing.Cancelled, Is.EqualTo(expected));
        var autoClose = new BeforeDoorAutoCloseEvent();
        entities.EventBus.RaiseLocalEvent(door, autoClose);
        Assert.That(autoClose.Cancelled, Is.EqualTo(expected));
    }
}

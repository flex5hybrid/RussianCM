#pragma warning disable RA0002 // Set driver input and speed at the shoreline before each movement step.

using System.Numerics;
using Content.IntegrationTests.Fixtures;
using HardpointIntegrityComponent = Content.Shared._RMC14.Vehicle.HardpointIntegrityComponent;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Vehicle;

[TestFixture]
public sealed class CMUVehicleWaterSpeedTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestCase(VehicleWeightClass.Weak, 0.40f, 0.20f)]
    [TestCase(VehicleWeightClass.Light, 0.55f, 0.35f)]
    [TestCase(VehicleWeightClass.Medium, 0.70f, 0.55f)]
    [TestCase(VehicleWeightClass.Heavy, 0.85f, 0.75f)]
    public async Task DrivingThroughWaterLimitsSpeed(VehicleWeightClass weight, float shallow, float deep)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);

            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var vehicle = SEntMan.SpawnAttachedTo("VehicleHumvee", center);
            var slots = Server.System<ItemSlotsSystem>();
            if (slots.GetItemOrNull(vehicle, "wheel-1") is not { } wheel)
            {
                wheel = SEntMan.SpawnAttachedTo("VehicleHumveeWheel", center);
                Assert.That(slots.TryInsert(vehicle, "wheel-1", wheel, null), Is.True);
            }
            var wheelHealth = SComp<HardpointIntegrityComponent>(wheel);
            var initialHealth = wheelHealth.Integrity;
            var driver = SEntMan.SpawnAttachedTo(null, map.GridCoords.Offset(new Vector2(3, 3)));
            SEntMan.EnsureComponent<HandsComponent>(driver);
            SEntMan.EnsureComponent<EyeComponent>(driver);
            var input = SEntMan.EnsureComponent<InputMoverComponent>(driver);
            Assert.That(Server.System<VehicleSystem>().TrySetOperator((vehicle, SComp<VehicleComponent>(vehicle)), driver), Is.True);

            var mover = SComp<GridVehicleMoverComponent>(vehicle);
            mover.WeightClass = weight;
            // Reach the target speed in one step to expose acceleration bypassing the water cap.
            mover.Acceleration = mover.ReverseAcceleration = 1000f;
            var system = Server.System<GridVehicleMoverSystem>();
            float Step(MoveButtons buttons, float entrySpeed)
            {
                input.HeldMoveButtons = buttons;
                mover.CurrentSpeed = entrySpeed;
                system.Update(1f / 60f);
                return mover.CurrentSpeed;
            }

            var forward = Step(MoveButtons.Up, 0);
            var reverse = Step(MoveButtons.Down, 0);
            Assert.That(forward, Is.Positive);
            Assert.That(reverse, Is.Negative);

            foreach (var (prototype, factor) in new[] { ("CMFloorShallowWaterEntity", shallow), ("CMFloorDeepWaterEntity", deep) })
            {
                var water = SEntMan.SpawnAttachedTo(prototype, center);
                Assert.That(Step(MoveButtons.Up, forward), Is.EqualTo(forward * factor).Within(0.001f));
                Assert.That(Step(MoveButtons.Down, reverse), Is.EqualTo(reverse * factor).Within(0.001f));
                Assert.That(Step(default, forward), Is.InRange(0f, forward * factor));
                var catwalk = SEntMan.SpawnAttachedTo("CMCatwalk", center);
                Assert.That(Step(MoveButtons.Down, 0), Is.EqualTo(reverse).Within(0.001f));
                SEntMan.DeleteEntity(catwalk);
                SEntMan.DeleteEntity(water);
            }

            Assert.That(Step(MoveButtons.Up, 0), Is.EqualTo(forward).Within(0.001f));
            Assert.That(wheelHealth.Integrity, Is.EqualTo(initialHealth));
        });
    }
}

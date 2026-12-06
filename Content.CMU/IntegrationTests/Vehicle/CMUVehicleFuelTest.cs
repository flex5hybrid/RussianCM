#pragma warning disable RA0002 // Exercise the fuel system at the movement and damage system boundaries.
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Blackfoot;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.CMU14.Blackfoot;
using Content.Shared.CMU14.Vehicle;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Robust.Server.GameStates;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Vehicle;

[TestFixture]
public sealed class CMUVehicleFuelTest : GameTest
{
    [Test]
    public async Task FuelDrainsEachTickButSamplesReachObservers()
    {
        var map = await Pair.CreateTestMap();
        EntityUid vehicle = default;
        NetEntity net = default;
        GameTick lastDirty = default;
        float previous = 0;
        float initial = 0;
        var updates = 0;
        const int ticks = 90;
        await Server.WaitAssertion(() =>
        {
            vehicle = SEntMan.SpawnEntity("VehicleTank", map.GridCoords);
            var tank = SEntMan.GetComponent<VehiclePowerSourceTankComponent>(vehicle);
            Server.System<VehiclePowerSourceSharedSystem>().SwitchEngine((vehicle, tank));
            Server.System<PvsOverrideSystem>().AddSessionOverride(vehicle, ServerSession!);
            net = SEntMan.GetNetEntity(vehicle);
            previous = initial = tank.Fuel;
            lastDirty = tank.LastModifiedTick;
        });

        for (var i = 0; i < ticks; i++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                var tank = SEntMan.GetComponent<VehiclePowerSourceTankComponent>(vehicle);
                Assert.That(tank.Fuel, Is.LessThan(previous));
                previous = tank.Fuel;
                if (tank.LastModifiedTick != lastDirty)
                    updates++;
                lastDirty = tank.LastModifiedTick;
            });
        }

        TestContext.Out.WriteLine($"Tank fuel changed on {ticks} sampled ticks and dirtied on {updates}.");
        Assert.That(updates, Is.InRange(1, ticks / 3));
        await Client.WaitAssertion(() =>
        {
            var sample = CEntMan.GetComponent<VehiclePowerSourceTankComponent>(CEntMan.GetEntity(net));
            Assert.That(sample.Fuel, Is.LessThan(initial));
            Assert.That(MathF.Round(sample.Fuel / sample.MaxFuel * 100),
                Is.EqualTo(MathF.Round(previous / sample.MaxFuel * 100)));
        });

        await Server.WaitAssertion(() =>
        {
            var tank = SEntMan.GetComponent<VehiclePowerSourceTankComponent>(vehicle);
            tank.Fuel = 0.001f;
        });
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var uid = CEntMan.GetEntity(net);
            Assert.That(CEntMan.GetComponent<VehiclePowerSourceTankComponent>(uid).Fuel, Is.Zero);
            Assert.That(CEntMan.GetComponent<VehicleMovementModeComponent>(uid).Enabled, Is.False);
        });
    }

    [Test]
    public async Task RestartKeepsGearCostAndMaintenanceKeepsIgnition()
    {
        var map = await Pair.CreateTestMap();
        EntityUid vehicle = default;
        await Server.WaitAssertion(() =>
        {
            vehicle = SEntMan.SpawnEntity("VehicleTank", map.GridCoords);
            var fuel = Server.System<VehiclePowerSourceSharedSystem>();
            var tank = SEntMan.GetComponent<VehiclePowerSourceTankComponent>(vehicle);
            var mover = SEntMan.GetComponent<GridVehicleMoverComponent>(vehicle);
            var mode = SEntMan.GetComponent<VehicleMovementModeComponent>(vehicle);
            mode.MoveMode = VehicleMovementStateList.Overdrive2;
            fuel.SwitchEngine((vehicle, tank));
            mover.IsMoving = true;
            var initial = tank.Fuel;
            fuel.ProcessFuel((vehicle, tank), 1);
            var drivingCost = initial - tank.Fuel;
            fuel.SwitchEngine((vehicle, tank));
            fuel.SwitchEngine((vehicle, tank));
            initial = tank.Fuel;
            fuel.ProcessFuel((vehicle, tank), 1);
            Assert.That(initial - tank.Fuel, Is.EqualTo(drivingCost));
            mover.IsMoving = false;
            initial = tank.Fuel;
            fuel.ProcessFuel((vehicle, tank), 1);
            Assert.That(initial - tank.Fuel, Is.LessThan(drivingCost));
            SEntMan.GetComponent<VehicleMaintenanceComponent>(vehicle).Mode = VehicleMaintenanceMode.Maintenance;
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var engine = SEntMan.GetComponent<CMUVehicleEngineSoundComponent>(vehicle);
            Assert.That(engine.Switched && engine.On, Is.True);
            SEntMan.GetComponent<VehicleMaintenanceComponent>(vehicle).Mode = VehicleMaintenanceMode.Operational;
            Assert.That(SEntMan.GetComponent<VehicleMovementModeComponent>(vehicle).Enabled, Is.True);
        });
    }

    [Test]
    public async Task GroundedBlackfootTaxisAndOnlyLeaksUntilRepaired()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var aircraft = SEntMan.SpawnEntity("VehicleBlackfoot", map.GridCoords);
            var flight = SEntMan.GetComponent<BlackfootFlightComponent>(aircraft);
            var fuel = Server.System<VehiclePowerSourceSharedSystem>();
            var tank = SEntMan.GetComponent<VehiclePowerSourceTankComponent>(aircraft);
            var initial = tank.Fuel;
            flight.State = BlackfootFlightState.Grounded;
            SEntMan.GetComponent<BlackfootTowComponent>(aircraft).TowVehicle = SEntMan.SpawnEntity(null, map.GridCoords);
            var canRun = new VehicleCanRunEvent((aircraft, SEntMan.GetComponent<VehicleComponent>(aircraft)));
            SEntMan.EventBus.RaiseLocalEvent(aircraft, ref canRun);
            Assert.That(canRun.CanRun, Is.True);

            fuel.ProcessFuel((aircraft, tank), 1);
            Assert.That(tank.Fuel, Is.EqualTo(initial));
            SEntMan.EnsureComponent<VehicleHardpointFailureComponent>(aircraft).ActiveFailures.Add(VehicleHardpointFailure.FuelLeak);
            fuel.ProcessFuel((aircraft, tank), 1);
            Assert.That(tank.Fuel, Is.LessThan(initial));
            Server.System<HardpointSystem>().ClearAllFailures(aircraft);
            initial = tank.Fuel;
            fuel.ProcessFuel((aircraft, tank), 1);
            Assert.That(tank.Fuel, Is.EqualTo(initial));

            flight.State = BlackfootFlightState.VTOL;
            fuel.ProcessFuel((aircraft, tank), 1);
            var flightCost = initial - tank.Fuel;
            flight.State = BlackfootFlightState.Idling;
            initial = tank.Fuel;
            fuel.ProcessFuel((aircraft, tank), 1);
            Assert.That(initial - tank.Fuel, Is.LessThan(flightCost));
            Server.System<BlackfootFlightSystem>().Crash((aircraft, flight));
            initial = tank.Fuel;
            fuel.ProcessFuel((aircraft, tank), 1);
            Assert.That(tank.Fuel, Is.EqualTo(initial));
        });
    }
}

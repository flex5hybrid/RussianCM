using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Vehicle;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.ActionBlocker;
using Content.Shared.Standing;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Vehicle;

public sealed class CMUTankCookOffCrewTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task RuptureKnocksDownCrewAndTemporarilyBlocksAttacks()
    {
        var map = await Pair.CreateTestMap();
        EntityUid crew = default;
        EntityUid outside = default;
        float ruptureDelay = default;
        float stunDuration = default;
        await Server.WaitAssertion(() =>
        {
            var tank = SEntMan.SpawnEntity("VehicleTank", map.GridCoords);
            Assert.That(Server.System<VehicleSystem>().TryGetInteriorEntryCoordinates(tank, 0, out var cabin), Is.True);
            crew = SEntMan.SpawnEntity("CMMobHuman", cabin);
            outside = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(0, 4)));

            var cookOff = SComp<TankCookOffComponent>(tank);
            cookOff.CrewFireDuration = 0; // Isolate stun recovery from fire damage.
            ruptureDelay = cookOff.RuptureDelay;
            stunDuration = (float) cookOff.CrewStunDuration.TotalSeconds;
            Assert.That(Server.System<TankCookOffSystem>().TryStartCookOff((tank, cookOff)), Is.True);
            Assert.That(Server.System<ActionBlockerSystem>().CanAttack(crew), Is.True);
        });

        await RunSeconds(ruptureDelay + stunDuration / 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(crew).MapUid, Is.EqualTo(map.MapUid));
            Assert.That(Server.System<StandingStateSystem>().IsDown(crew), Is.True);
            Assert.That(Server.System<ActionBlockerSystem>().CanAttack(crew), Is.False);
            Assert.That(Server.System<ActionBlockerSystem>().CanAttack(outside), Is.True);
        });

        await RunSeconds(stunDuration / 2 + 0.25f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<ActionBlockerSystem>().CanAttack(crew), Is.True));
    }
}

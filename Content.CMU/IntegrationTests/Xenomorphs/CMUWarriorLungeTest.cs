using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Movement.Components;
using Content.Shared._RMC14.Movement;
using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUWarriorLungeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task LateLaunchUsesInputPositionOnlyAcrossClearGround(bool tank, bool stale)
    {
        var map = await Pair.CreateTestMap();
        var start = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
        var later = start.Offset(new Vector2(0, 0.65f));
        EntityUid warrior = default;
        EntityUid victim = default;
        await Server.WaitPost(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = -3; x <= 6; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", start.Offset(new Vector2(0, -0.1f)));
            victim = SEntMan.SpawnAtPosition("CMMobHuman", start.Offset(new Vector2(3, 0)));
            Server.System<SharedTransformSystem>().SetCoordinates(warrior, start);
        });
        await Pair.RunTicksSync(2);
        GameTick input = default;
        await Server.WaitPost(() =>
        {
            input = SGameTiming.CurTick;
            Server.System<SharedTransformSystem>().SetCoordinates(warrior, later);
        });
        await Pair.RunTicksSync(stale ? 12 : 1);
        await Server.WaitAssertion(() =>
        {
            var transform = Server.System<SharedTransformSystem>();
            if (tank)
            {
                // Only the edge of the hull overlaps the Warrior's old footprint.
                SEntMan.SpawnAtPosition("VehicleTank", start.Offset(new Vector2(0, -1.7f)));
            }

            var live = transform.GetMapCoordinates(warrior);
            var expected = tank || stale ? live : transform.ToMapCoordinates(start);
            Lunge(warrior, victim, input);
            var active = SEntMan.GetComponent<XenoActiveLungeComponent>(warrior);
            Assert.That(active.Origin.Position.X, Is.EqualTo(expected.Position.X).Within(0.01f));
            Assert.That(active.Origin.Position.Y, Is.EqualTo(expected.Position.Y).Within(0.01f));
            Assert.That(transform.GetMapCoordinates(warrior), Is.EqualTo(active.Origin));
        });
    }

    [Test]
    public async Task StrafingWarriorLaunchesAlongTheAimLine()
    {
        var map = await Pair.CreateTestMap();
        EntityUid warrior = default;
        EntityUid victim = default;
        await Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
            victim = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(4f, 0)));
            var physics = Server.System<SharedPhysicsSystem>();
            physics.SetLinearVelocity(warrior, new Vector2(0, 6));
            Lunge(warrior, victim);

            var velocity = physics.GetMapLinearVelocity(warrior);
            Assert.That(velocity.X, Is.Positive);
            Assert.That(velocity.Y, Is.EqualTo(0f).Within(0.001f),
                "Walking sideways must not add a second direction to the lunge impulse.");
        });
        await Pair.RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.EqualTo(victim)));
    }

    [Test]
    public async Task LungeReachesVictimOnTranslatedRotatedGrid()
    {
        var map = await Pair.CreateTestMap();
        EntityUid warrior = default;
        EntityUid victim = default;
        await Server.WaitAssertion(() =>
        {
            var transform = Server.System<SharedTransformSystem>();
            transform.SetLocalPosition(map.Grid.Owner, new Vector2(30, 40));
            transform.SetLocalRotation(map.Grid.Owner, Angle.FromDegrees(90));
            warrior = SEntMan.SpawnEntity("CMXenoWarrior", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            victim = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(2.5f, 0.5f)));
            Lunge(warrior, victim);
        });

        await Pair.RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.EqualTo(victim),
                "A grid's position and rotation must not change which direction the warrior lunges."));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task BarricadeOnlyBlocksLungeWhenItIsBeforeVictim(bool inFront)
    {
        var map = await Pair.CreateTestMap();
        EntityUid warrior = default;
        EntityUid victim = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = 0; x <= 5; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), plating);
            warrior = SEntMan.SpawnEntity("CMXenoWarrior", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            victim = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(2.5f, 0.5f)));
            var barricade = SEntMan.SpawnEntity("CMBarricadeMetal", map.GridCoords.Offset(new Vector2(inFront ? 1.5f : 4.5f, 0.5f)));
            Server.System<SharedTransformSystem>().SetLocalRotation(barricade, Angle.FromDegrees(90));
            Lunge(warrior, victim);
        });

        await Pair.RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling,
                Is.EqualTo(inFront ? null : (EntityUid?) victim),
                "Only a barricade on the path to the victim may cancel the grab."));
    }

    [Test]
    public async Task LungeDoesNotRewindMovingVictimToItsStartingPosition()
    {
        var map = await Pair.CreateTestMap();
        EntityUid warrior = default;
        EntityUid victim = default;
        await Server.WaitAssertion(() =>
        {
            warrior = SEntMan.SpawnEntity("CMXenoWarrior", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            victim = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(2.5f, 0.5f)));
            Lunge(warrior, victim);
            Server.System<SharedTransformSystem>().SetCoordinates(victim,
                map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
        });

        await Pair.RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.EqualTo(victim));
            Assert.That(Server.System<SharedTransformSystem>().GetWorldPosition(victim).X,
                Is.LessThan(Server.System<SharedTransformSystem>().ToMapCoordinates(
                    map.GridCoords.Offset(new Vector2(2, 0.5f))).Position.X),
                "Contact must not teleport the victim back to the position stored when the lunge began.");
        });
    }

    [TestCase(true, false, true)]
    [TestCase(false, false, false)]
    [TestCase(true, true, false)]
    public async Task CrossingPathsRequireContactAtTheSameTime(bool simultaneous, bool wall, bool shouldGrab)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var transform = Server.System<SharedTransformSystem>();
            var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
            var victim = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(1.8f, 0)));
            Lunge(warrior, victim);
            Assert.That(SEntMan.HasComponent<ThrownItemComponent>(warrior), Is.True);

            // Feed the two real solve callbacks known poses. No native collision or landing
            // message is delivered between them, as when both bodies cross in one step.
            var victimStart = simultaneous ? new Vector2(1.5f, -2.5f) : new Vector2(2.4f, 0f);
            var victimEnd = origin.Offset(new Vector2(2.5f, 1.1f));
            transform.SetCoordinates(victim, origin.Offset(victimStart));
            if (wall)
            {
                Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
                SEntMan.SpawnAtPosition("CMWallMetal", origin.Offset(Vector2.UnitX));
            }

            const float step = 1f / 30f;
            var before = new PhysicsUpdateBeforeSolveEvent(false, step);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref before);
            transform.SetCoordinates(warrior, origin.Offset(new Vector2(2.4f, 0)));
            transform.SetCoordinates(victim, victimEnd);
            var after = new PhysicsUpdateAfterSolveEvent(false, step);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref after);

            if (wall)
            {
                // Both bodies ended past the wall. Landing must not revive the blocked lunge.
                var land = new LandEvent(null, false);
                SEntMan.EventBus.RaiseLocalEvent(warrior, ref land);
            }

            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling,
                Is.EqualTo(shouldGrab ? victim : (EntityUid?) null));
            Assert.That(SEntMan.HasComponent<XenoLungeStunnedComponent>(victim), Is.EqualTo(shouldGrab));
            Assert.That(transform.GetMapCoordinates(victim), Is.EqualTo(transform.ToMapCoordinates(victimEnd)));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FirstContactStopsFiveTileLungeAtTwoTiles(bool interceptor)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var transform = Server.System<SharedTransformSystem>();
            var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            for (var x = 0; x <= 6; x++)
                Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            var warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
            var selected = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(5, 0)));
            var approaching = interceptor ? SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(3, 0))) : selected;
            Lunge(warrior, selected);

            // The first contact occurs well before the aim point. It must resolve
            // during this solve, without waiting for landing or the rest of the dash.
            transform.SetCoordinates(warrior, origin.Offset(Vector2.UnitX));
            transform.SetCoordinates(approaching, origin.Offset(new Vector2(2.8f, 0)));
            var before = new PhysicsUpdateBeforeSolveEvent(false, 1f / 30f);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref before);
            transform.SetCoordinates(warrior, origin.Offset(new Vector2(2, 0)));
            transform.SetCoordinates(approaching, origin.Offset(new Vector2(2.6f, 0)));
            var after = new PhysicsUpdateAfterSolveEvent(false, 1f / 30f);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref after);

            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.EqualTo(approaching));
            Assert.That(SEntMan.HasComponent<StunnedComponent>(approaching), Is.True);
            Assert.That(SEntMan.HasComponent<ThrownItemComponent>(warrior), Is.False);
            Assert.That(Server.System<SharedPhysicsSystem>().GetMapLinearVelocity(warrior), Is.EqualTo(Vector2.Zero));
            if (interceptor)
                Assert.That(SEntMan.HasComponent<StunnedComponent>(selected), Is.False);
        });
    }

    [TestCase(250, 1.5f, false, false, true)]
    [TestCase(450, 1.5f, false, false, false)]
    [TestCase(250, 2.2f, false, false, false)]
    [TestCase(250, 1.5f, true, false, false)]
    [TestCase(250, 1.5f, false, true, false)]
    public async Task GraceRequiresRecentMovementAndClearReach(int ageMs, float distance, bool teleport, bool wall, bool shouldGrab)
    {
        var map = await Pair.CreateTestMap();
        var session = await Server.AddDummySession();
        await Pair.RunTicksSync(16);
        await Server.WaitAssertion(() =>
        {
            var transform = Server.System<SharedTransformSystem>();
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 3; x++)
            for (var y = -3; y <= 1; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var aim = origin.Offset(new Vector2(2f, 0));
            var warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
            var marine = SEntMan.SpawnAtPosition("CMMobHuman", aim);
            Server.PlayerMan.SetAttachedEntity(session, warrior);

            // The history must already exist at launch. The marine has moved off the
            // line since the attacking player saw them at the aimed position.
            var live = aim.Offset(new Vector2(0, -distance));
            transform.SetCoordinates(marine, live);
            var history = SEntMan.GetComponent<LagCompensationComponent>(marine).Positions;
            history.Clear();
            var steps = teleport ? 1 : 8;
            for (var i = 0; i <= steps; i++)
            {
                var fraction = (float) i / steps;
                var time = SGameTiming.CurTime - TimeSpan.FromMilliseconds(ageMs * (1 - fraction));
                history.Enqueue((time, aim.Offset(new Vector2(0, -distance * fraction)), Angle.Zero));
            }
            var ticks = (uint) Math.Ceiling(ageMs / SGameTiming.TickPeriod.TotalMilliseconds);
            Server.System<SharedRMCLagCompensationSystem>().SetLastRealTick(session.UserId, SGameTiming.CurTick - ticks);
            Lunge(warrior, marine);
            Assert.That(SEntMan.GetComponent<XenoActiveLungeComponent>(warrior).TargetCoordinates,
                Is.EqualTo(transform.ToMapCoordinates(aim)));
            if (wall)
                SEntMan.SpawnAtPosition("CMWallMetal", aim.Offset(-Vector2.UnitY));

            var before = new PhysicsUpdateBeforeSolveEvent(false, 1f / 30f);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref before);
            transform.SetCoordinates(warrior, aim);
            var after = new PhysicsUpdateAfterSolveEvent(false, 1f / 30f);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref after);

            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling,
                Is.EqualTo(shouldGrab ? marine : (EntityUid?) null));
            Assert.That(SEntMan.HasComponent<XenoLungeStunnedComponent>(marine), Is.EqualTo(shouldGrab));
            Assert.That(transform.GetMapCoordinates(marine), Is.EqualTo(transform.ToMapCoordinates(live)));
        });
    }

    [Test]
    public async Task InterceptorConsumesLungeBeforeNestedLandingOrSecondHit()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
            var selected = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(Vector2.UnitX));
            var interceptor = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(0.6f, 0)));
            Lunge(warrior, selected);
            var flight = SEntMan.GetComponent<ThrownItemComponent>(warrior);
            var staleHit = new ThrowDoHitEvent(warrior, selected, flight);
            SEntMan.EventBus.RaiseLocalEvent(warrior, ref staleHit);
            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.Null);
            var hit = new ThrowDoHitEvent(warrior, interceptor, flight);
            SEntMan.EventBus.RaiseLocalEvent(warrior, ref hit);
            var secondHit = new ThrowDoHitEvent(warrior, selected, flight);
            SEntMan.EventBus.RaiseLocalEvent(warrior, ref secondHit);

            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.EqualTo(interceptor));
            Assert.That(SEntMan.HasComponent<XenoLungeStunnedComponent>(interceptor), Is.True);
            Assert.That(SEntMan.HasComponent<XenoLungeStunnedComponent>(selected), Is.False);
        });
    }

    [TestCase(false, false, true)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    public async Task FirstSweptContactMustBeDuringTheOriginalThrow(bool expires, bool replaced, bool shouldGrab)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
            // Create and select the farther marine first. Both will finish in landing reach.
            var far = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(2.4f, 0)));
            var near = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(1.6f, 0)));
            Lunge(warrior, far);
            var flight = SEntMan.GetComponent<ThrownItemComponent>(warrior);

            const float step = 1f / 30f;
            if (expires)
                flight.LandTime = SGameTiming.CurTime + TimeSpan.FromSeconds(step * 0.1f);

            var before = new PhysicsUpdateBeforeSolveEvent(false, step);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref before);
            if (replaced)
                Assert.That(Server.System<ThrowingSystem>().TryThrow(warrior, Vector2.UnitX), Is.True);
            Server.System<SharedTransformSystem>().SetCoordinates(warrior, origin.Offset(new Vector2(2.5f, 0)));
            var after = new PhysicsUpdateAfterSolveEvent(false, step);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref after);

            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.EqualTo(shouldGrab ? near : (EntityUid?) null));
            Assert.That(SEntMan.HasComponent<XenoLungeStunnedComponent>(near), Is.EqualTo(shouldGrab));
            Assert.That(SEntMan.HasComponent<XenoLungeStunnedComponent>(far), Is.False);
        });
    }

    [Test]
    public async Task LandingCannotReachThroughNewCover()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
            var victim = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(2f, 0)));
            Lunge(warrior, victim);
            var transform = Server.System<SharedTransformSystem>();
            Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var barricade = SEntMan.SpawnAtPosition("CMBarricadeMetal", origin.Offset(Vector2.UnitX));
            transform.SetLocalRotation(barricade, Angle.FromDegrees(90));
            // Use the physical fixture's center, since directional barricades sit on a tile edge.
            var center = Server.System<SharedPhysicsSystem>().GetHardAABB(barricade).Center;
            var mapId = transform.GetMapCoordinates(warrior).MapId;
            transform.SetMapCoordinates(warrior, new MapCoordinates(center - new Vector2(0.6f, 0), mapId));
            transform.SetMapCoordinates(victim, new MapCoordinates(center + new Vector2(0.6f, 0), mapId));

            var land = new LandEvent(null, false);
            SEntMan.EventBus.RaiseLocalEvent(warrior, ref land);
            Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.Null);
            Assert.That(SEntMan.HasComponent<XenoLungeStunnedComponent>(victim), Is.False);
        });
    }

    private void Lunge(EntityUid warrior, EntityUid victim, GameTick? input = null)
    {
        var ev = new XenoLungeActionEvent
        {
            Entity = victim,
            LaunchTick = input,
            Target = SEntMan.GetComponent<TransformComponent>(victim).Coordinates,
        };
        SEntMan.EventBus.RaiseLocalEvent(warrior, ev);
    }
}

using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Weapons.Ranged.Flamer;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;

namespace Content.IntegrationTests.CMU14.Weapons;

public sealed class CMUFlamerFootprintTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private TestMapData _map = default!;

    [SetUp]
    public async Task SetUpFloor()
    {
        _map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = -8; x <= 8; x++)
            for (var y = -8; y <= 8; y++)
                maps.SetTile(_map.Grid, new Vector2i(x, y), _map.Tile.Tile);
        });
    }

    [Test]
    public async Task LooseTankShowsStockStreamReach()
    {
        await Server.WaitAssertion(() =>
        {
            var tank = SSpawnAtPosition("RMCTankFlamer", _map.GridCoords);
            var flamer = Server.System<SharedRMCFlamerSystem>();
            Assert.That(flamer.TryGetEffectiveFuel((tank, SComp<RMCFlamerTankComponent>(tank)), out _, out var fuel), Is.True);
            Assert.That(fuel.Radius, Is.EqualTo(5));
        });
    }

    [TestCase("RMCWeaponFlamer")]
    [TestCase("CMUFlamerDrone")]
    public async Task EachShotHitsATargetOnlyOnceAcrossTiles(string gunId)
    {
        var start = new EntityCoordinates(_map.Grid, 0.5f, 0.5f);
        var end = new EntityCoordinates(_map.Grid, 3.5f, 0.5f);
        EntityUid gun = default, center = default, boundary = default;
        await Server.WaitAssertion(() =>
        {
            gun = SSpawnAtPosition(gunId, start);
            if (gunId == "CMUFlamerDrone")
            {
                var containers = Server.System<SharedContainerSystem>();
                var slot = containers.GetContainer(gun, SComp<RMCFlamerAmmoProviderComponent>(gun).ContainerId);
                Assert.That(containers.Insert(SSpawnAtPosition("CMUFlamerDroneFuelTank", start), slot), Is.True);
            }

            center = SSpawnAtPosition("RMCTargetHuman", new EntityCoordinates(_map.Grid, 1.5f, 0.5f));
            boundary = SSpawnAtPosition("RMCTargetHuman", new EntityCoordinates(_map.Grid, 3f, 0.5f));
            // Measure only the direct impact, independent of the targets' periodic burn ticks.
            SEntMan.RemoveComponent<FlammableComponent>(center);
            SEntMan.RemoveComponent<FlammableComponent>(boundary);
        });

        FixedPoint2 firstHit = default;
        for (var shot = 1; shot <= 2; shot++)
        {
            await Server.WaitAssertion(() => Server.System<SharedRMCFlamerSystem>().ShootFlamer(
                (gun, SComp<RMCFlamerAmmoProviderComponent>(gun)), (gun, SComp<GunComponent>(gun)), null, start, end));
            await Server.WaitRunTicks(30);
            await Server.WaitAssertion(() =>
            {
                var damage = Server.System<DamageableSystem>();
                if (shot == 1)
                {
                    firstHit = damage.GetTotalDamage(center);
                    Assert.That(firstHit, Is.GreaterThan(FixedPoint2.Zero));
                }

                Assert.That(damage.GetTotalDamage(center), Is.EqualTo(firstHit * shot));
                Assert.That(damage.GetTotalDamage(boundary), Is.EqualTo(firstHit * shot),
                    "Overlapping the last two tiles should deal one direct hit per shot.");
            });
        }
    }

    [Test]
    public async Task DirectHitReducesStandingBurnUntilReentry()
    {
        var start = new EntityCoordinates(_map.Grid, 0.5f, 0.5f);
        var fire = start.Offset(Vector2.UnitX * 2);
        EntityUid target = default;
        await Server.WaitAssertion(() =>
        {
            target = SSpawnAtPosition("RMCTargetHuman", fire);
            var gun = SSpawnAtPosition("RMCWeaponFlamer", start);
            Server.System<SharedRMCFlamerSystem>().ShootFlamer((gun, SComp<RMCFlamerAmmoProviderComponent>(gun)),
                (gun, SComp<GunComponent>(gun)), null, start, fire);
        });
        await Server.WaitRunTicks(15);
        var reduced = await NextBurn(target);
        await Server.WaitAssertion(() => Server.System<SharedTransformSystem>().SetCoordinates(target, fire.Offset(Vector2.UnitY * 3)));
        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<SteppingOnFireComponent>(target), Is.False,
                "Leaving all flames should end the continuous exposure.");
            Server.System<SharedTransformSystem>().SetCoordinates(target, fire);
        });
        await Server.WaitRunTicks(5);
        Assert.That(await NextBurn(target), Is.EqualTo(reduced * 2),
            "Returning to an existing flame must restore full standing damage.");
    }

    private async Task<FixedPoint2> NextBurn(EntityUid target)
    {
        FixedPoint2 before = default, delta = default;
        await Server.WaitAssertion(() => before = Server.System<DamageableSystem>().GetTotalDamage(target));
        for (var tick = 0; tick < 90 && delta == 0; tick++)
        {
            await Server.WaitRunTicks(1);
            await Server.WaitAssertion(() => delta = Server.System<DamageableSystem>().GetTotalDamage(target) - before);
        }
        Assert.That(delta, Is.GreaterThan(FixedPoint2.Zero), "The stationary target should take a burn tick.");
        return delta;
    }

    [Test]
    public async Task DirectImpactIsReducedOnlyWhileAlreadyBurning()
    {
        var start = new EntityCoordinates(_map.Grid, 0.5f, 0.5f);
        var end = start.Offset(Vector2.UnitX * 3);
        EntityUid gun = default, target = default, reference = default;
        FixedPoint2 firstHit = default;
        await Server.WaitAssertion(() =>
        {
            gun = SSpawnAtPosition("RMCWeaponFlamer", start);
            reference = SSpawnAtPosition("RMCTargetHuman", start.Offset(Vector2.UnitX));
            SEntMan.RemoveComponent<FlammableComponent>(reference);
            target = SSpawnAtPosition("RMCTargetHuman", end);
            // Keep real ignition and extinguishing, but isolate impact damage from periodic ticks.
            SComp<FlammableComponent>(target).NextUpdate = TimeSpan.MaxValue;
            Fire(start, end);
        });
        await Server.WaitRunTicks(15);
        await Server.WaitAssertion(() =>
        {
            firstHit = Server.System<DamageableSystem>().GetTotalDamage(reference);
            Assert.That(firstHit, Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(target), Is.EqualTo(firstHit));
            Assert.That(Server.System<SharedRMCFlammableSystem>().IsOnFire(target), Is.True);
            Fire(start, end);
        });
        await Server.WaitRunTicks(15);
        var nextRow = Vector2.UnitY * 4;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(target), Is.EqualTo(firstHit * 1.75f));
            Server.System<SharedTransformSystem>().SetCoordinates(target, end.Offset(nextRow));
            Server.System<SharedTransformSystem>().SetCoordinates(gun, start.Offset(nextRow));
        });
        await Server.WaitRunTicks(5);
        FixedPoint2 beforeColdShot = default;
        await Server.WaitAssertion(() =>
        {
            Server.System<SharedRMCFlammableSystem>().Extinguish(target);
            Assert.That(Server.System<SharedRMCFlammableSystem>().IsOnFire(target), Is.False);
            beforeColdShot = Server.System<DamageableSystem>().GetTotalDamage(target);
            Fire(start.Offset(nextRow), end.Offset(nextRow));
        });
        await Server.WaitRunTicks(15);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(target) - beforeColdShot, Is.EqualTo(firstHit)));

        void Fire(EntityCoordinates from, EntityCoordinates to) =>
            Server.System<SharedRMCFlamerSystem>().ShootFlamer((gun, SComp<RMCFlamerAmmoProviderComponent>(gun)),
                (gun, SComp<GunComponent>(gun)), null, from, to);
    }

    [TestCase("RMCNapalmUT", 1f, 1f)]
    [TestCase("RMCNapalmB", 1f, 1.25f)]
    [TestCase("RMCNapalmHighCombustion", 1f, 1.25f)]
    [TestCase("RMCNapalmX", 1f, 2f)]
    [TestCase("RMCNapalmX", 0.5f, 1.5f)]
    public async Task DroneFuelScalesOnlyTheDirectHit(string reagent, float fraction, float scale)
    {
        EntityUid handheldTarget = default, droneTarget = default;
        await Server.WaitAssertion(() =>
        {
            handheldTarget = FireLastUnit("RMCWeaponFlamerUnloaded", 0.5f);
            droneTarget = FireLastUnit("CMUFlamerDrone", 4.5f);
        });
        await Server.WaitRunTicks(15);
        await Server.WaitAssertion(() =>
        {
            var damage = Server.System<DamageableSystem>();
            var impact = damage.GetTotalDamage(handheldTarget);
            Assert.That(impact, Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(damage.GetTotalDamage(droneTarget), Is.EqualTo(impact * scale));
        });

        EntityUid FireLastUnit(string gunId, float y)
        {
            var start = new EntityCoordinates(_map.Grid, 0.5f, y);
            var end = start.Offset(Vector2.UnitX);
            var gun = SSpawnAtPosition(gunId, start);
            var tank = SSpawnAtPosition("CMUFlamerDroneFuelTank", start);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(tank, SComp<RMCFlamerTankComponent>(tank).SolutionId, out var solution), Is.True);
            solutions.RemoveAllSolution(solution!.Value);
            Assert.That(solutions.TryAddReagent(solution.Value, reagent, fraction), Is.True);
            if (fraction < 1f)
                Assert.That(solutions.TryAddReagent(solution.Value, "RMCNapalmUT", 1f - fraction), Is.True);
            var containers = Server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(tank, containers.GetContainer(gun, SComp<RMCFlamerAmmoProviderComponent>(gun).ContainerId)), Is.True);
            var target = SSpawnAtPosition("RMCTargetHuman", end);
            SEntMan.RemoveComponent<FlammableComponent>(target);
            Server.System<SharedRMCFlamerSystem>().ShootFlamer((gun, SComp<RMCFlamerAmmoProviderComponent>(gun)),
                (gun, SComp<GunComponent>(gun)), null, start, end);
            Assert.That(solution.Value.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.Zero));
            return target;
        }
    }

    [TestCase(0.50f, 10, 100, 5)]
    [TestCase(0.95f, 10, 100, 5)]
    [TestCase(0.05f, -10, 100, 5)]
    [TestCase(0.50f, 2, 100, 2)]
    [TestCase(0.95f, 3, 1, 1)]
    [TestCase(0.95f, 10, 1, 1)]
    public async Task StockStream(float startX, int targetX, int fuel, int length)
    {
        var fires = await Shoot("RMCWeaponFlamer", null, startX, new(targetX, 0), fuel, 5, length);
        var direction = Math.Sign(targetX);
        Assert.That(fires, Is.EquivalentTo(Enumerable.Range(1, length).Select(x => new Vector2i(x * direction, 0))));
    }

    [Test]
    public async Task UpgradedTankRespectsTheStockNozzlesReach()
    {
        var fires = await Shoot("RMCWeaponFlamerUnloaded", "RMCTankFlamerUpgraded", 0.5f, new(10, 0),
            50, 5, 5, "RMCNapalmUTTank");
        Assert.That(fires, Is.EquivalentTo(Enumerable.Range(1, 5).Select(x => new Vector2i(x, 0))));
    }

    [Test]
    public async Task ObliqueStreamStopsAtTheClickedTile()
    {
        var fires = await Shoot("RMCWeaponFlamer", null, 0.5f, new(2, 1), 100, 5, 2);
        Assert.That(fires, Is.EquivalentTo(new Vector2i[] { new(1, 0), new(2, 1) }));
    }

    [TestCase(3)]
    [TestCase(10)]
    public async Task LastUnitOfGelPaysForOneWideRow(int targetX)
    {
        // CMU14: M240 tanks project B-gel's whole reach of 7 (RMCFlamerTankComponent.ReachFraction).
        var fires = await Shoot("RMCWeaponFlamerUnloaded", "RMCTankFlamerBGel", 0.95f, new(targetX, 0), 1, 7, 1);
        Assert.That(fires, Is.EquivalentTo(new Vector2i[] { new(1, 0), new(1, 1) }));
    }

    [TestCase("RMCWeaponFlamerUnloaded", "RMCTankFlamerBGel", 7, new int[] { 2, 3, 3, 3, 3, 3, 3 })] // CMU14: full B-gel reach
    [TestCase("RMCWeaponFlamerUnloaded", "RMCTankFlamerColony", 3, new int[] { 1, 1, 1 })] // CMU14: LC9 keeps 60% in the stream
    [TestCase("RMCWeaponFlamerSpec", "RMCTankFlamerLargeB", 6, new int[] { 2, 3, 3, 4, 5, 5 })]
    [TestCase("RMCWeaponFlamerSpec", "RMCTankFlamerLarge", 5, new int[] { 1, 2, 3, 3, 4 })]
    public async Task ConeWidths(string gun, string tank, int reach, int[] widths)
    {
        var fires = await Shoot(gun, tank, 0.95f, new(10, 0), 50, reach, reach);
        var expected = widths.SelectMany((width, row) =>
            Enumerable.Range(-((width - 1) / 2), width).Select(y => new Vector2i(row + 1, y)));
        Assert.That(fires, Is.EquivalentTo(expected));
    }

    [TestCase(1, 1, 4)]
    [TestCase(-1, 1, 4)]
    [TestCase(-1, -1, 4)]
    [TestCase(1, -1, 4)]
    [TestCase(-2, -1, 5)]
    [TestCase(1, 2, 5)]
    public async Task DiagonalGelBurnsASolidBand(int dx, int dy, int cost)
    {
        var fires = await Shoot("RMCWeaponFlamerSpec", "RMCTankFlamerLargeB", 0.5f, new(10 * dx, 10 * dy), 50, 6, cost);
        Assert.That(fires.Count, Is.GreaterThan(15), "B-gel should still cover a wide area when aimed diagonally.");
        Assert.That(fires, Does.Not.Contain(Vector2i.Zero));
        foreach (var column in fires.GroupBy(tile => tile.X))
            Assert.That(column.Count(), Is.EqualTo(column.Max(tile => tile.Y) - column.Min(tile => tile.Y) + 1));
        foreach (var row in fires.GroupBy(tile => tile.Y))
            Assert.That(row.Count(), Is.EqualTo(row.Max(tile => tile.X) - row.Min(tile => tile.X) + 1));
    }

    [Test]
    public async Task WallStopsTheStreamAndItsFuelCost()
    {
        await Server.WaitAssertion(() => SSpawnAtPosition("CMWallMetal", new EntityCoordinates(_map.Grid, 3.5f, 0.5f)));
        var fires = await Shoot("RMCWeaponFlamer", null, 0.95f, new(8, 0), 50, 5, 3);
        Assert.That(fires, Is.EquivalentTo(new Vector2i[] { new(1, 0), new(2, 0), new(3, 0) }));
    }

    private async Task<HashSet<Vector2i>> Shoot(string gunId, string? tankId, float startX, Vector2i targetTile,
        int fuel, int reach, int cost, string? refill = null)
    {
        var preview = new HashSet<Vector2i>();
        var fires = new HashSet<Vector2i>();
        await Server.WaitAssertion(() =>
        {
            var start = new EntityCoordinates(_map.Grid, startX, 0.5f);
            var target = new EntityCoordinates(_map.Grid, targetTile + new Vector2(0.5f));
            var gun = SSpawnAtPosition(gunId, start);
            var provider = SComp<RMCFlamerAmmoProviderComponent>(gun);
            var containers = Server.System<SharedContainerSystem>();
            var slot = containers.GetContainer(gun, provider.ContainerId);
            if (tankId != null)
                Assert.That(containers.Insert(SSpawnAtPosition(tankId, start), slot), Is.True);
            var tank = slot.ContainedEntities.Single();
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(tank, "rmc_flamer_tank", out var solutionEnt, out var solution), Is.True);
            if (refill != null)
                solutions.TryAddReagent(solutionEnt!.Value, refill, FixedPoint2.New(fuel));
            solution!.RemoveSolution(solution.Volume - FixedPoint2.New(fuel));
            solutions.UpdateChemicals(solutionEnt!.Value);
            var flamer = Server.System<SharedRMCFlamerSystem>();
            Assert.That(flamer.TryGetTankFireSpec((tank, SComp<RMCFlamerTankComponent>(tank)), out var spec), Is.True);
            Assert.That(spec.Radius, Is.EqualTo(reach));
            Assert.That(flamer.TryGetPreviewTiles((gun, provider), start, target, out var tiles), Is.True);
            var maps = Server.System<SharedMapSystem>();
            foreach (var tile in tiles!)
                Assert.That(preview.Add(maps.CoordinatesToTile(_map.Grid, _map.Grid.Comp, tile.Coordinates)), Is.True);

            flamer.ShootFlamer((gun, provider), (gun, SComp<GunComponent>(gun)), null, start, target);
            Assert.That(solution.Volume, Is.EqualTo(FixedPoint2.New(fuel - cost)));
            if (fuel == cost)
                Assert.That(flamer.TryGetPreviewTiles((gun, provider), start, target, out _), Is.False);
        });

        await Server.WaitRunTicks(60);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            foreach (var (_, transform) in SEntMan.EntityQuery<TileFireComponent, TransformComponent>())
            {
                if (transform.GridUid == _map.Grid.Owner)
                    Assert.That(fires.Add(maps.TileIndicesFor(_map.Grid, _map.Grid.Comp, transform.Coordinates)), Is.True);
            }
            Assert.That(fires, Is.EquivalentTo(preview));
        });
        return fires;
    }
}

using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.Client.CMU14.ZLevels.Lighting;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.ZLevels;

[TestFixture]
public sealed class CMUZRenderQueryTest : GameTest
{
    [Test]
    public async Task LightingAndRenderingReuseOnlyMatchingWorldGeometry()
    {
        await Client.WaitAssertion(() =>
        {
            var levels = Client.System<CMUClientZLevelsSystem>();
            var lighting = Client.System<CMUZLevelProjectedLightingSystem>();
            var tiles = Client.ResolveDependency<ITileDefinitionManager>();
            var frame = Client.ResolveDependency<IGameTiming>().CurFrame;
            var maps = Client.System<SharedMapSystem>();
            var transform = Client.System<SharedTransformSystem>();
            var uid = maps.CreateMap(out var id, runMapInit: true);
            var grid = maps.CreateGridEntity(id);
            try
            {
                var floor = new Tile(tiles["Plating"].TileId);
                var lattice = new Tile(tiles["Lattice"].TileId);
                for (var x = -5; x <= 5; x++)
                for (var y = -5; y <= 5; y++)
                    maps.SetTile(grid, new Vector2i(x, y), floor);

                var query = levels.ViewOpenings;
                var bounds = new Box2(-2.9f, -2.9f, 2.9f, 2.9f);
                var result = new List<Box2>();
                var grids = new List<Entity<MapGridComponent>>();
                bool Find(uint at, int limit = 513) => query.Find(levels.OpeningCache, at, id, bounds,
                    result, out _, limit, grids, maps, transform, tiles);

                Assert.That(Find(frame), Is.False);
                var tick = grid.Comp.LastTileModifiedTick;
                for (var x = -1; x <= 0; x++)
                for (var y = -1; y <= 0; y++)
                    maps.SetTile(grid, new Vector2i(x, y), lattice);

                Assert.That(lighting.TryUpdateCurrentViewOpenings(id, bounds, Vector2.Zero, 512, 0), Is.True);
                Assert.That(query.Reused, Is.False);
                Assert.That(Find(frame), Is.True);
                Assert.That(query.Reused, Is.True);
                Assert.That(result, Is.EqualTo(new[] { new Box2(-1, -1, 1, 1) }));
                result.Clear();
                Assert.That(Find(frame), Is.True);
                Assert.That(result, Has.Count.EqualTo(1), "Consumers cannot mutate the cached snapshot");

                maps.SetTile(grid, Vector2i.Zero, floor);
                Assert.That(grid.Comp.LastTileModifiedTick, Is.EqualTo(tick));
                Assert.That(Find(frame), Is.True);
                Assert.That(query.Reused, Is.False);
                Assert.That(result, Has.Count.EqualTo(2));
                Assert.That(result.Any(b => b.Contains(new Vector2(0.5f, 0.5f))), Is.False);
                Assert.That(Find(frame, 1), Is.True);
                Assert.That(query.Reused, Is.False);
                Assert.That(result, Has.Count.EqualTo(1));

                Find(frame);
                transform.SetLocalPosition(grid, new Vector2(0.05f, 0));
                Find(frame);
                Assert.That(query.Reused, Is.False);
                Assert.That(result.Min(b => b.Left), Is.EqualTo(-0.95f).Within(0.001f));
                Find(frame + 1);
                Assert.That(query.ReusedAcrossFrames, Is.True);
                Find(frame + 1);
                Assert.That(query.Reused, Is.True);
                Assert.That(query.ReusedAcrossFrames, Is.False);
                bounds = new Box2(-0.1f, -0.1f, 0.1f, 0.1f);
                Find(frame + 1);
                Assert.That(query.Reused, Is.False);
                CEntMan.DeleteEntity(grid.Owner);
                Assert.That(Find(frame + 1), Is.False);
                Assert.That(query.Reused, Is.False);
                Assert.That(result, Is.Empty);
            }
            finally
            {
                CEntMan.DeleteEntity(uid);
            }
        });
    }
}

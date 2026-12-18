#pragma warning disable RA0002 // Author a local client network and camera without replicating a round.
using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.Client.Viewport;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.ZLevels;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Moq;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.ZLevels;

[TestFixture]
public sealed class CMUZRenderPassTest : GameTest
{
    [Test]
    public async Task LowerStackIsCopiedOnceBeforeBaseAndClosedFloorSkipsIt()
    {
        await Client.WaitAssertion(() =>
        {
            var maps = Client.System<SharedMapSystem>();
            var tiles = Client.ResolveDependency<ITileDefinitionManager>();
            var upper = maps.CreateMap(out var id, runMapInit: true);
            var lower = maps.CreateMap(runMapInit: true);
            var bottom = maps.CreateMap(runMapInit: true);
            var grid = maps.CreateGridEntity(id);
            var network = CEntMan.AddComponent<CMUZLevelsNetworkComponent>(upper);
            var config = Client.CfgMan;
            var diagnostic = config.GetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled);
            var grace = config.GetCVar(CMUZLevelsCVars.LowerRenderVisibilityGrace);
            var scale = config.GetCVar(CMUZRenderSettings.SecondaryScale);
            var crop = config.GetCVar(CMUZRenderSettings.Crop);
            var split = config.GetCVar(CMUZRenderSettings.SplitRegions);
            var adaptive = config.GetCVar(CMUZRenderSettings.AdaptiveRefresh);
            var scenery = config.GetCVar(CMUZRenderSettings.CacheScenery);
            var control = new ScalingViewport { RenderZLevels = true };

            try
            {
                config.SetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled, true);
                config.SetCVar(CMUZLevelsCVars.LowerRenderVisibilityGrace, 0.18f);
                config.SetCVar(CMUZRenderSettings.AdaptiveRefresh, false);
                config.SetCVar(CMUZRenderSettings.CacheScenery, true);
                config.SetCVar(CMUZRenderSettings.SplitRegions, true);
                config.SetCVar(CMUZRenderSettings.SecondaryScale, 0.75f);
                config.SetCVar(CMUZRenderSettings.Crop, true);
                void Link(EntityUid map, int depth)
                {
                    var member = CEntMan.AddComponent<CMUZLevelMapComponent>(map);
                    member.Depth = depth;
                    member.NetworkUid = upper;
                    network.ZLevels.Add(depth, map);
                }

                Link(upper, 0);
                Link(lower, -1);
                Link(bottom, -2);
                var camera = CEntMan.SpawnAtPosition(null, new EntityCoordinates(upper, Vector2.Zero));
                var eye = CEntMan.EnsureComponent<EyeComponent>(camera).Eye;
                eye.Position = new MapCoordinates(Vector2.Zero, id);
                CEntMan.EnsureComponent<CMUZLevelViewerComponent>(camera);
                control.Eye = eye;

                var floor = new Tile(tiles["Plating"].TileId);
                for (var x = -13; x <= 13; x++)
                for (var y = -10; y <= 10; y++)
                    maps.SetTile(grid, new Vector2i(x, y), floor);

                var hole = new Vector2i(-4, 2);
                maps.SetTile(grid, hole, new Tile(tiles["Lattice"].TileId));

                // The headless Clyde viewport has no projection; supply stock camera math
                // for the main view and record the actual content draw calls.
                var size = new Vector2i(640, 480);
                control.ViewportSize = size;
                Assert.That(control.TryGetRenderWorldBounds(out var bounds), Is.True);
                var admitted = new List<int>();
                Box2[] openings = [new(-4, 2, -3, 3)];
                Assert.That(control.TryGetLightingDepths(camera, upper, id, bounds, openings, 8, 512, admitted));
                Assert.That(admitted, Is.EqualTo(new[] { -1, -2 }));
                Assert.That(control.TryGetLightingDepths(camera, upper, id, bounds, [], 8, 512, admitted));
                Assert.That(admitted, Is.Empty);
                Assert.That(control.TryGetLightingDepths(lower, upper, id, bounds, openings, 8, 512, admitted), Is.False);
                var source = new Mock<IClydeViewport>();
                source.SetupAllProperties();
                source.SetupGet(v => v.Size).Returns(size);
                source.Object.Eye = eye;
                source.Object.RenderScale = Vector2.One;
                source.Object.ClearColor = Color.Red;
                source.Setup(v => v.LocalToWorld(It.IsAny<Vector2>())).Returns((Vector2 point) =>
                    ScalingViewport.ProjectViewportLocalToMap(point, size, Vector2.One, source.Object.Eye!));
                source.Setup(v => v.GetWorldToLocalMatrix()).Returns(() =>
                {
                    source.Object.Eye!.GetViewMatrix(out var matrix, new Vector2(1, -1) * EyeManager.PixelsPerMeter);
                    matrix.Translation += size / 2f;
                    return matrix;
                });
                var events = new List<string>();
                source.Setup(v => v.Render()).Callback(() =>
                    events.Add($"map {((ScalingViewport.ZEye) source.Object.Eye!).Depth} clear={source.Object.ClearColor.HasValue}"));
                var handle = new Mock<IRenderHandle>();
                var screen = new Mock<DrawingHandleScreen>(new object[] { null! });
                handle.SetupGet(h => h.DrawingHandleScreen).Returns(screen.Object);
                handle.Setup(h => h.RenderInRenderTarget(It.IsAny<IRenderTarget>(), It.IsAny<Action>(), It.IsAny<Color?>()))
                    .Callback((IRenderTarget _, Action draw, Color? _) => draw());
                UIBox2 copy = default;
                screen.Setup(s => s.DrawTextureRectRegion(It.IsAny<Texture>(), It.IsAny<UIBox2>(), null, null))
                    .Callback((Texture _, UIBox2 destination, UIBox2? _, Color? _) =>
                    {
                        events.Add("copy");
                        copy = destination;
                    });

                control.RenderZLevelPasses(source.Object, handle.Object);
                var stats = ScalingViewport.LastZRenderDebugStats;
                Assert.That(stats.LowerPassesRendered, Is.EqualTo(2));
                Assert.That(stats.SecondaryPixels, Is.LessThan(stats.FullSizePixels / 4));
                Assert.That(copy.Width, Is.LessThan(size.X));
                Assert.That(copy.Height, Is.LessThan(size.Y));
                Assert.That(events, Is.EqualTo(new[] { "copy", "map 0 clear=False" }));
                Assert.That(source.Object.Eye, Is.SameAs(eye));
                Assert.That(source.Object.ClearColor, Is.EqualTo(Color.Red));

                events.Clear();
                config.SetCVar(CMUZRenderSettings.SecondaryScale, 1f);
                config.SetCVar(CMUZRenderSettings.Crop, false);
                control.RenderZLevelPasses(source.Object, handle.Object);
                Assert.That(events, Is.EqualTo(new[] { "map -2 clear=True", "map -1 clear=False", "map 0 clear=False" }));

                events.Clear();
                maps.SetTile(grid, hole, floor);
                control.RenderZLevelPasses(source.Object, handle.Object);
                Assert.That(stats.LowerPassesRendered, Is.Zero);
                Assert.That(events, Is.EqualTo(new[] { "map 0 clear=True" }));
                Assert.That(stats.LowerRenderGraceActive, Is.False);

                config.SetCVar(CMUZRenderSettings.SecondaryScale, 0.75f);
                config.SetCVar(CMUZRenderSettings.Crop, true);
                var lattice = new Tile(tiles["Lattice"].TileId);
                var left = new Vector2i(-8, -5);
                var right = new Vector2i(7, 5);
                maps.SetTile(grid, left, lattice);
                maps.SetTile(grid, right, lattice);
                events.Clear();
                control.RenderZLevelPasses(source.Object, handle.Object);
                Assert.That(stats.LowerRegions, Is.EqualTo(2));
                Assert.That(stats.LowerPassesRendered, Is.EqualTo(4));
                Assert.That(stats.SecondaryPixels, Is.LessThan(stats.FullSizePixels / 4));
                Assert.That(events, Is.EqualTo(new[] { "copy", "copy", "map 0 clear=False" }));

                // No actual clock sleeps. Repeated draws during this headless frame can use
                // the same cumulative images, but editing either tile must invalidate them.
                config.SetCVar(CMUZRenderSettings.AdaptiveRefresh, true);
                control.RenderZLevelPasses(source.Object, handle.Object);
                control.RenderZLevelPasses(source.Object, handle.Object);
                events.Clear();
                control.RenderZLevelPasses(source.Object, handle.Object);
                Assert.That(stats.ReusedLowerPasses, Is.EqualTo(4));
                Assert.That(stats.ReusedStaticPasses, Is.EqualTo(2));
                Assert.That(stats.ReusedDeepPasses, Is.EqualTo(2));
                Assert.That(stats.LowerPassesRendered, Is.Zero);
                Assert.That(events, Is.EqualTo(new[] { "copy", "copy", "map 0 clear=False" }));
                maps.SetTile(grid, left, floor);
                control.RenderZLevelPasses(source.Object, handle.Object);
                Assert.That(stats.ReusedLowerPasses, Is.Zero);
                Assert.That(stats.LowerRegions, Is.EqualTo(1));
                Assert.That(stats.LowerPassesRendered, Is.EqualTo(2));
                control.RenderZLevelPasses(source.Object, handle.Object);
                Assert.That(stats.ReusedDeepPasses, Is.EqualTo(1));

                // Turning off adaptive refresh must discard the timed image immediately,
                // even when the camera, tiles and frame time are all unchanged.
                config.SetCVar(CMUZRenderSettings.AdaptiveRefresh, false);
                control.RenderZLevelPasses(source.Object, handle.Object);
                Assert.That(stats.ReusedDeepPasses, Is.Zero);
                Assert.That(stats.LowerPassesRendered, Is.EqualTo(2));
                maps.SetTile(grid, right, floor);
                control.RenderZLevelPasses(source.Object, handle.Object);
                Assert.That(stats.LowerRegions, Is.Zero);
                Assert.That(stats.ReusedLowerPasses, Is.Zero);
            }
            finally
            {
                control.ViewportSize = Vector2i.One;
                config.SetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled, diagnostic);
                config.SetCVar(CMUZLevelsCVars.LowerRenderVisibilityGrace, grace);
                config.SetCVar(CMUZRenderSettings.SecondaryScale, scale);
                config.SetCVar(CMUZRenderSettings.Crop, crop);
                config.SetCVar(CMUZRenderSettings.SplitRegions, split);
                config.SetCVar(CMUZRenderSettings.AdaptiveRefresh, adaptive);
                config.SetCVar(CMUZRenderSettings.CacheScenery, scenery);
                CEntMan.DeleteEntity(upper);
                CEntMan.DeleteEntity(lower);
                CEntMan.DeleteEntity(bottom);
            }
        });
    }
}

using System.Numerics;
using System.Text.Json;
using System.Threading;
using Robust.Shared.Maths;
using Robust.Shared.Map;
using Robust.Shared.Containers;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Administration.Logs;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Shared.Administration.Logs;
using Content.Client.Administration.UI.Logs;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Administration;

[TestFixture]
public sealed class CMUIncidentLogTest : GameTest
{
    public override PoolSettings PoolSettings => new()
    {
        AdminLogsEnabled = true,
        DummyTicker = false,
        Connected = true,
    };

    [SidedDependency(Side.Server)] private readonly IAdminLogManager _logs = null!;
    [SidedDependency(Side.Server)] private readonly IServerDbManager _database = null!;
    [SidedDependency(Side.Server)] private readonly GameTicker _ticker = null!;

    [Test]
    public async Task GridTileAndSurroundingsAreFrozenAtEventTime()
    {
        var map = await Pair.CreateTestMap();
        var marker = Guid.NewGuid();
        var tile = new Vector2i(-34, 13);
        MapCoordinates world = default;
        await Server.WaitPost(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            maps.SetTile(map.Grid, tile, map.Tile.Tile);
            maps.SetTile(map.Grid, tile + new Vector2i(1, 0), map.Tile.Tile);
            var grid = map.Grid.Owner;
            var at = maps.GridTileToLocal(grid, map.Grid.Comp, tile);
            world = maps.GridTileToWorld(grid, map.Grid.Comp, tile);
            var item = SSpawnAtPosition("CMWirecutter", at.Offset(Vector2.UnitX));
            var hidden = SSpawnAtPosition("CMWirecutter", at);
            var bag = SSpawnAtPosition(null, at);
            var containers = Server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(hidden, containers.EnsureContainer<Container>(bag, "hidden")));
            _logs.Add(LogType.ExplosiveDepressurization, LogImpact.High,
                $"Pressure loss at {tile:position} on grid {grid:grid} {marker}");
            SEntMan.DeleteEntity(item);
        });
        var query = new LogFilter { Round = _ticker.RoundId, Search = marker.ToString() };
        var hit = (await _logs.CurrentRoundLogs(query)).Single();
        var focus = hit.Points!.Single();
        Assert.That(focus.X, Is.EqualTo((int) MathF.Floor(world.X)));
        Assert.That(focus.Y, Is.EqualTo((int) MathF.Floor(world.Y)));
        var scene = await ((AdminLogManager) _logs).CMUGetScene(query.Round.Value, hit.Id, CancellationToken.None);
        Assert.That(scene, Is.Not.Null);
        const int center = CMUIncidentScene.Width * CMUIncidentScene.Radius + CMUIncidentScene.Radius;
        Assert.That(scene!.Tiles[center], Is.GreaterThan(0));
        var cells = Enumerable.Range(0, scene.Objects.Length / 2)
            .Where(i => scene.Symbols[scene.Objects[i * 2 + 1]].Prototype == "CMWirecutter")
            .Select(i => (int) scene.Objects[i * 2]).ToArray();
        Assert.That(cells, Is.EqualTo(new[] { center + 1 }));
        query.CMUExactId = hit.Id;
        await PoolManager.WaitUntil(Server, async () =>
        {
            await foreach (var doc in _database.GetAdminLogsJson(query))
            {
                using (doc)
                {
                    var stored = doc.RootElement.GetProperty("cmuScene").Deserialize<CMUIncidentScene>(JsonSerializerOptions.Web);
                    Assert.That(stored!.Objects, Is.EqualTo(scene.Objects));
                    Assert.That(stored.Symbols, Is.EqualTo(scene.Symbols));
                    Assert.That(stored.Tiles, Is.EqualTo(scene.Tiles));
                }
                return true;
            }
            return false;
        });
    }

    [Test]
    public async Task CharacterSpritesRebuildFromStoredGearWithoutLiveEntities()
    {
        var map = await Pair.CreateTestMap();
        CMUIncidentScene scene = null!;
        CMULogPoint focus = default;
        const int center = CMUIncidentScene.Width * CMUIncidentScene.Radius + CMUIncidentScene.Radius;
        await Server.WaitAssertion(() =>
        {
            var actor = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var hat = SSpawnAtPosition("CMHeadCapSPP", map.GridCoords);
            var held = SSpawnAtPosition("CMWirecutter", map.GridCoords);
            var transform = Server.System<SharedTransformSystem>();
            transform.SetWorldRotation(actor, Angle.FromDegrees(90));
            Assert.That(Server.System<InventorySystem>().TryEquip(actor, hat, "head", silent: true, force: true));
            Assert.That(Server.System<SharedHandsSystem>().TryPickup(actor, held, checkActionBlocker: false, animate: false));
            var pos = transform.GetMapCoordinates(actor);
            focus = new CMULogPoint((int) pos.MapId, (int) MathF.Floor(pos.X), (int) MathF.Floor(pos.Y), "crew", null);
            var captured = Server.System<CMUIncidentSceneSystem>().Capture(focus);
            SEntMan.DeleteEntity(actor);
            scene = JsonSerializer.Deserialize<CMUIncidentScene>(
                JsonSerializer.Serialize(captured, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
            var figure = scene.Actors!.Single();
            Assert.That(figure.Doll, Is.Not.Null);
            Assert.That(scene.Poses![3 * figure.ObjectIndex + 2], Is.EqualTo(64));
            Assert.That(figure.Gear.Select(g => g.Prototype), Does.Contain("CMHeadCapSPP").And.Contain("CMWirecutter"));
        });

        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap();
            var log = new SharedAdminLog(1, LogType.BulletHit, LogImpact.High, DateTime.UtcNow, "hit", [], [focus]);
            view.SetEvent(log);
            view.SetScene(scene);
            var preview = view.PreviewAt(center);
            view.SetScene(scene);
            Assert.That(view.PlacedCount, Is.EqualTo(1), "Duplicate replies must not stack multiple copies");
            var sprite = CEntMan.GetComponent<SpriteComponent>(preview);
            Assert.That(sprite.AllLayers.Count(layer => layer.Visible), Is.GreaterThan(2));
            Assert.That(Client.System<InventorySystem>().TryGetSlotEntity(preview, "head", out var head));
            var hand = scene.Actors!.Single().Gear.Single(g => g.Hand != null).Slot;
            Assert.That(Client.System<SharedHandsSystem>().TryGetHeldItem(preview, hand, out var tool));
            view.SetEvent(log);
            Assert.That(CEntMan.EntityExists(preview), Is.False);
            Assert.That(CEntMan.EntityExists(head), Is.False);
            Assert.That(CEntMan.EntityExists(tool), Is.False);
        });
    }

    [Test]
    public async Task EarlierScenesUseFullConnectedWorldSprites()
    {
        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap();
            const int center = CMUIncidentScene.Width * CMUIncidentScene.Radius + CMUIncidentScene.Radius;
            view.SetEvent(new SharedAdminLog(2, LogType.ExplosiveDepressurization, LogImpact.High, DateTime.UtcNow,
                "pressure", [], [new CMULogPoint(4, -16, 1, "Hypersleep", null)]));
            var cells = Enumerable.Repeat((byte) 1, CMUIncidentScene.Width * CMUIncidentScene.Width).ToArray();
            view.SetScene(new CMUIncidentScene("Hypersleep", ["CMFloorSteel"], cells,
                [new CMUSceneSymbol("CMWallMetalAlmayer", "wall", CMUSceneKind.Wall),
                 new CMUSceneSymbol("RMCHyperSleepChamberPVE", "chamber", CMUSceneKind.Structure),
                 new CMUSceneSymbol("CMChair", "chair", CMUSceneKind.Structure),
                 new CMUSceneSymbol("CMAirlock", "airlock", CMUSceneKind.OpenDoor)],
                [center, 0, center + 1, 0, center - 1, 1, center + 9, 2, center - 9, 3], false));
            Assert.That(view.PlacedCount, Is.EqualTo(5));
            var wall = CEntMan.GetComponent<SpriteComponent>(view.PreviewAt(center));
            var next = CEntMan.GetComponent<SpriteComponent>(view.PreviewAt(center + 1));
            Assert.That(wall.AllLayers.Count(layer => layer.Visible), Is.GreaterThanOrEqualTo(4));
            Assert.That(wall.AllLayers.Select(l => l.RsiState), Is.Not.EqualTo(next.AllLayers.Select(l => l.RsiState)));
            view.ClearSprites();
            Assert.That(view.PlacedCount, Is.Zero);
        });
    }

    [Test]
    public async Task ControlledCharacterHasOneIdentityInSceneAndMovement()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        await Server.WaitAssertion(() =>
        {
            var original = session.AttachedEntity;
            var player = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var transform = Server.System<SharedTransformSystem>();
            var recorder = Server.System<CMUIncidentSceneSystem>();
            var pos = transform.GetMapCoordinates(player);
            var point = new CMULogPoint((int) pos.MapId, (int) MathF.Floor(pos.X), (int) MathF.Floor(pos.Y), "Crew", null);
            try
            {
                Assert.That(Server.PlayerMan.SetAttachedEntity(session, player, true));
                var frame = recorder.CaptureMotion(DateTime.UtcNow);
                var actor = recorder.Capture(point).Actors!.Single(a => a.Track != 0);
                var sample = frame.People.Single(p => p.Key == actor.Track);
                Assert.That(sample.Position, Is.EqualTo(pos.Position));
                Assert.That(sample.Doll, Is.EqualTo(actor.Doll));
                transform.SetWorldPosition(player, pos.Position + Vector2.UnitX);
                var later = recorder.CaptureMotion(frame.At.AddMilliseconds(200));
                Assert.That(later.People.Single(p => p.Key == actor.Track).Position,
                    Is.EqualTo(pos.Position + Vector2.UnitX));
            }
            finally
            {
                Server.PlayerMan.SetAttachedEntity(session, original, true);
                SEntMan.DeleteEntity(player);
            }
        });
    }

    [Test]
    public async Task ReplayIncludesNearbyEventsAndRealMovementOnly()
    {
        var now = DateTime.UtcNow;
        var who = Guid.NewGuid();
        var anchor = new SharedAdminLog(20, LogType.BulletHit, LogImpact.Extreme, now, "hit", [who],
            [new CMULogPoint(7, 20, 20, "Sam", who)]);
        var other = anchor with { Id = 21, Type = LogType.Chat, Impact = LogImpact.Low, Message = "help | Heard by: bystander",
            Players = [], Date = now.AddSeconds(1), Points = [new CMULogPoint(7, 23, 18, "Lee", null)] };
        await Server.WaitAssertion(() =>
        {
            var system = Server.System<CMUIncidentSceneSystem>();
            var person = new CMUIncidentSceneSystem.MotionPoint(2, 7, new Vector2(20.5f), 0, false, "Sam", "CMMobHuman", null);
            system.RecordMotion(5, new(now.AddMilliseconds(-200), [person, person with { Key = 3, Map = 8 }]));
            system.RecordMotion(5, new(now, [person with { Position = new Vector2(21.5f, 20.5f) }]));
            system.RecordMotion(5, new(now.AddMilliseconds(200), [person with { Position = new Vector2(28, 21) }]));
            var tracks = system.ReadMotion(5, anchor, out var limited);
            Assert.That(limited, Is.False);
            Assert.That(tracks, Has.Length.EqualTo(1));
            Assert.That(tracks[0].Samples, Has.Length.EqualTo(2));
            Assert.That(CMUIncidentMap.Sample(tracks[0].Samples, -100, out var pos, out _));
            Assert.That(pos, Is.EqualTo(new Vector2(5f, 4.5f)));
            Assert.That(CMUIncidentMap.Sample(tracks[0].Samples, 200, out _, out _), Is.False);
            Assert.That(CMUIncidentMap.Sample([new(0, 0, 0, 0, false), new(200, 200, 250, 0, false)],
                120, out _, out _), Is.False, "Never interpolate teleports");
            Assert.That(CMUIncidentMap.Sample([new(0, 0, 0, 0, false), new(1500, 32, 32, 0, false)],
                750, out _, out _), Is.False, "Never fill recording gaps");
            Assert.That(system.ReadMotion(4, anchor, out _), Is.Empty);

            var replay = Content.Server.Administration.Logs.AdminLogsEui.BuildReplay(anchor, [other,
                anchor with { Id = 19, Points = null, Date = now.AddSeconds(-2) },
                other with { Id = 23, Date = now.AddSeconds(7) },
                anchor with { Id = 25, Points = [new CMULogPoint(8, 20, 20, "Sam", who)] },
                other with { Id = 27, Points = [new CMULogPoint(7, 25, 20, "Lee", null)] }, anchor], tracks, false);
            Assert.That(replay.Cues.Select(c => c.Id), Is.EqualTo(new[] { 19, 20, 21 }));
            Assert.That(replay.Cues[^1].Message, Is.EqualTo("help"));
            Assert.That(replay.Cues[^1].Cells, Is.EqualTo(new byte[] { 25 }));
            system.RecordMotion(5, new(now.AddMinutes(11), []));
            Assert.That(system.ReadMotion(5, anchor, out _), Is.Empty);
        });
    }

    [Test]
    public async Task HitRetainsPositionAfterDeletionAndDatabaseFlush()
    {
        var map = await Pair.CreateTestMap();
        var marker = Guid.NewGuid();
        await Server.WaitPost(() =>
        {
            var target = SSpawnAtPosition(null, map.GridCoords);
            FixedPoint2 amount = 5;
            _logs.Add(LogType.BulletHit, LogImpact.Medium, $"{target:target} took {amount:damage} damage {marker}");
            SEntMan.DeleteEntity(target);
        });

        var query = new LogFilter { Round = _ticker.RoundId, Search = marker.ToString() };
        var cached = (await _logs.CurrentRoundLogs(query)).Single();
        Assert.That(cached.Impact, Is.EqualTo(LogImpact.Extreme));
        Assert.That(cached.Points, Has.Length.EqualTo(1));

        await PoolManager.WaitUntil(Server, async () =>
        {
            await foreach (var record in _database.GetAdminLogs(query))
            {
                Assert.That(record.Points, Is.EqualTo(cached.Points));
                Assert.That(record.Impact, Is.EqualTo(cached.Impact));
                return true;
            }

            return false;
        });
    }
}

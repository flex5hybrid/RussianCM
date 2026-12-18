using System.Collections.Generic;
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
using Content.Shared.Body.Part;
using Content.Shared.Chat;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts.Events;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.CMU14.Medical.Presentation.Visuals;
using Content.Shared.Humanoid;
using Robust.Client.Graphics;
using Content.Client.Administration.UI.Logs;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Wieldable;
using Content.Server.CMU14.ZLevels.Core;
using Robust.Shared.Map.Components;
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
    public async Task RifleWieldAndFlashUseTheGameSpritesAndRewind()
    {
        var map = await Pair.CreateTestMap();
        var now = DateTime.UtcNow;
        CMUReplayTrack track = null!;
        CMULogPoint point = default;
        await Server.WaitAssertion(() =>
        {
            var actor = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var gun = SSpawnAtPosition("RMCWeaponRifleM54C", map.GridCoords);
            var recorder = Server.System<CMUIncidentSceneSystem>();
            var wield = Server.System<SharedWieldableSystem>();
            var pos = Server.System<SharedTransformSystem>().GetMapCoordinates(actor);
            point = new((int) pos.MapId, (int) MathF.Floor(pos.X), (int) MathF.Floor(pos.Y), "crew", null);
            Assert.That(Server.System<SharedHandsSystem>().TryPickup(actor, gun, checkActionBlocker: false, animate: false));
            var lowered = recorder.CaptureMotion(now);
            Assert.That(wield.TryWield(gun, actor));
            var raised = recorder.CaptureMotion(now.AddMilliseconds(200));
            var raisedGear = recorder.Capture(point).Actors!.Single().Gear.Single(g => g.Hand != null);
            Assert.That(raisedGear.Wielded);
            Assert.That(wield.TryUnwield(gun, actor, true));
            var last = recorder.CaptureMotion(now.AddMilliseconds(400));
            var log = new SharedAdminLog(1, LogType.RMCGunShot, LogImpact.Low, now, "fire", [], [point]);
            track = CMUIncidentSceneSystem.BuildTracks([lowered, raised, last], log, out _).Single();
            Assert.That(track.Hands!.Select(h => h.Items.Single().Wielded), Is.EqualTo(new[] { false, true, false }));
            SEntMan.DeleteEntity(actor);
        });

        var flash = new CMUIncidentSceneSystem.FlashPoint(now, point.Map, "MuzzleFlashEffect", track.Key,
            new(point.X, point.Y), new(0.2f, 0.1f), 1f);
        var flashes = CMUIncidentSceneSystem.BuildFlashes([new(now, [], Flashes: [flash, flash with { Map = -1 }])], point, now);
        Assert.That(flashes.Single().Offset, Is.EqualTo(flash.Offset));
        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap();
            view.SetEvent(new SharedAdminLog(1, LogType.RMCGunShot, LogImpact.Low, now, "fire", [], [point]));
            view.StartMotion([track]);
            view.SetFlashes(flashes);
            Assert.That(view.FlashFrame("MuzzleFlashEffect", 0), Is.Zero);
            Assert.That(view.FlashFrame("MuzzleFlashEffect", 70), Is.EqualTo(1));
            Assert.That(view.FlashFrame("MuzzleFlashEffect", 400), Is.EqualTo(-1));
            view.Seek(0, null, 0);
            var sprite = CEntMan.GetComponent<SpriteComponent>(view.PreviewAt(40));
            bool Raised() => sprite.AllLayers.Any(layer => layer.Visible &&
                layer.RsiState.Name is "wielded-inhand-left" or "wielded-inhand-right");
            Assert.That(Raised(), Is.False);
            view.Seek(200, null, 0);
            Assert.That(Raised(), Is.True);
            Assert.That(view.DescribeCell(40), Does.Contain("(wielded)"));
            view.Seek(400, null, 0);
            Assert.That(Raised(), Is.False);
            view.Seek(200, null, 0);
            Assert.That(Raised(), Is.True);
        });
    }

    [Test]
    public async Task FollowSwitchesAtTheRecordedLandingInBothDirections()
    {
        var now = DateTime.UtcNow;
        var point = new CMULogPoint(2, 10, 10, "", null);
        var person = new CMUIncidentSceneSystem.MotionPoint(5, 2, new(10, 10), 0, false, "Sam", "CMMobHuman", null);
        CMUIncidentSceneSystem.MotionFrame[] frames =
        [
            new(now, [person]),
            new(now.AddMilliseconds(200), [person with { Map = 9 }]),
            new(now.AddMilliseconds(400), [person with { Map = 9 }]),
        ];
        var changes = Content.Server.Administration.Logs.AdminLogsEui.MapChanges(frames, now, 5);
        Assert.That(changes, Is.EqualTo(new[] { new CMUMapChange(0, 200, 2, 9) }));
        Assert.That(Content.Server.Administration.Logs.AdminLogsEui.ReplayOrigin(point, frames, now.AddMilliseconds(180), 5).Map, Is.EqualTo(2));
        var upper = Content.Server.Administration.Logs.AdminLogsEui.ReplayOrigin(point, frames, now.AddMilliseconds(200), 5);
        Assert.That(upper.Map, Is.EqualTo(9));
        await Client.WaitAssertion(() =>
        {
            var log = new SharedAdminLog(1, LogType.Chat, LogImpact.Low, now, "test", [], [point]);
            var window = new CMUReplayWindow(0, -60000, 60000, point, null, null, true, Crossings: changes);
            var clip = new CMUIncidentReplay([], [], false, window);
            using var start = new CMUReplayPanel(log, null, clip, () => { }, at: 0);
            start.Follow(5);
            using var forward = new CMUReplayPanel(log, null, clip, () => { }, start.Settings, 0);
            long? load = null;
            forward.PageRequested += (offset, _, _, _) => load = offset;
            forward.Advance(0.21f);
            Assert.That(load, Is.EqualTo(200));
            using var reverse = new CMUReplayPanel(log, null, clip with { Window = window with { Origin = upper } },
                () => { }, start.Settings, 400);
            reverse.PageRequested += (offset, _, _, _) => load = offset;
            reverse.PlayMinutes(-1);
            reverse.Advance(0.41f);
            Assert.That(load, Is.Zero);
        });
    }

    [Test]
    public async Task RecordedLevelsAreRestrictedToTheHistoricalNetwork()
    {
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            var network = levels.CreateZNetwork();
            var lower = maps.CreateMap(runMapInit: true);
            var upper = maps.CreateMap(runMapInit: true);
            var recorder = Server.System<CMUIncidentSceneSystem>();
            var point = new CMULogPoint((int) SEntMan.GetComponent<MapComponent>(lower).MapId, 0, 0, "", null);
            var other = (int) SEntMan.GetComponent<MapComponent>(upper).MapId;
            var now = DateTime.UtcNow.AddSeconds(5);
            try
            {
                foreach (var map in new[] { lower, upper })
                {
                    var grid = SEntMan.EnsureComponent<MapGridComponent>(map);
                    maps.SetTile(map, grid, Vector2i.Zero, new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId));
                }
                Assert.That(levels.TryAddMapsIntoZNetwork(network, new() { [lower] = -1, [upper] = 0 }));
                for (var i = 0; i < 10; i++)
                    recorder.SampleTerrain(now);
                var options = recorder.RecordedLevels(_ticker.RoundId, point, now);
                Assert.That(options, Is.EqualTo(new[] { new CMUReplayLevel(point.Map, -1), new CMUReplayLevel(other, 0) }));
                Assert.That(recorder.RecordedLevels(_ticker.RoundId + 1, point, now), Is.Null);
            }
            finally
            {
                SEntMan.DeleteEntity(upper);
                SEntMan.DeleteEntity(lower);
                SEntMan.DeleteEntity(network);
            }
            Assert.That(recorder.RecordedLevels(_ticker.RoundId, point, now), Has.Length.EqualTo(2));
        });
    }

    [Test]
    public async Task EarlierScenesUseFullConnectedWorldSprites()
    {
        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap();
            const int center = CMUIncidentScene.Width * CMUIncidentScene.Radius + CMUIncidentScene.Radius;
            var pressure = new SharedAdminLog(2, LogType.ExplosiveDepressurization, LogImpact.High, DateTime.UtcNow,
                "pressure", [], [new CMULogPoint(4, -16, 1, "Hypersleep", null)]);
            view.SetEvent(pressure);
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
            var chair = view.PreviewAt(center + 9);
            using var following = new CMUIncidentMap();
            following.SetEvent(pressure);
            following.SetScene(view.Scene, view);
            view.ClearSprites();
            Assert.That(view.PlacedCount, Is.Zero);
            Assert.That(following.PreviewAt(center + 9), Is.EqualTo(chair));
            Assert.That(CEntMan.EntityExists(chair));
            Assert.That(following.PlacedCount, Is.EqualTo(5));
            following.ClearSprites();
            Assert.That(CEntMan.EntityExists(chair), Is.False);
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
                var log = new SharedAdminLog(1, LogType.Chat, LogImpact.Low, frame.At, "speech", [], [point]);
                var track = CMUIncidentSceneSystem.BuildTracks([frame], log, out _, portraits: recorder.Portraits)
                    .Single(t => t.Key == actor.Track);
                var portrait = track.Portraits!.Single().Portrait;
                Assert.That(portrait.Skin, Is.EqualTo(actor.Skin).And.Not.Null);
                Assert.That(portrait.Eyes, Is.EqualTo(actor.Eyes));
                Assert.That(portrait.Gear, Is.Empty);
                transform.SetWorldPosition(player, pos.Position + Vector2.UnitX);
                var movement = recorder.CaptureMovement().Single(p => p.Key == actor.Track);
                Assert.That(movement.Position, Is.EqualTo(pos.Position + Vector2.UnitX));
                Assert.That(recorder.CaptureMovement(), Is.Empty, "Standing still produces no extra movement frames.");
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
        Task<CMUIncidentSceneSystem.MotionFrame[]> tail = null!, otherRound = null!, previous = null!;
        await Server.WaitAssertion(() =>
        {
            var system = Server.System<CMUIncidentSceneSystem>();
            var person = new CMUIncidentSceneSystem.MotionPoint(2, 7, new Vector2(20.5f), 0, false, "Sam", "CMMobHuman", null);
            system.RecordMotion(5, new(now.AddMilliseconds(-200), [person, person with { Key = 3, Map = 8 }]));
            system.RecordMotion(5, new(now, [person with { Position = new Vector2(21.5f, 20.5f) }]));
            system.RecordMotion(5, new(now.AddMilliseconds(200), [person with { Position = new Vector2(28, 21) }]));
            tail = system.ReplayFrames(5, now, CancellationToken.None);
            otherRound = system.ReplayFrames(4, now, CancellationToken.None);
            system.RecordMotion(6, new(now.AddMinutes(11), [person]));
            previous = system.ReplayFrames(5, now, CancellationToken.None);
        });
        Assert.That(await otherRound, Is.Empty);
        Assert.That(await previous, Is.Empty);
        var tracks = CMUIncidentSceneSystem.BuildTracks(await tail, anchor, out var limited);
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

        CMUMotionSample[] turn = [new(0, 0, 0, 250, false), new(200, 80, 0, 6, false)];
        Assert.That(CMUIncidentMap.Sample(turn, 100, out var stopped, out _));
        Assert.That(stopped, Is.EqualTo(Vector2.Zero), "A character cannot interpolate this jump.");
        Assert.That(CMUIncidentMap.Sample(turn, 100, out var halfway, out var facing, vehicle: true));
        Assert.That(halfway.X, Is.EqualTo(1.25f));
        Assert.That(facing.Facing, Is.Zero, "Vehicles turn across the zero heading by the short path.");

        var replay = Content.Server.Administration.Logs.AdminLogsEui.BuildReplay(anchor, [other,
            anchor with { Id = 19, Points = null, Date = now.AddSeconds(-2) },
            other with { Id = 23, Date = now.AddSeconds(7) },
            anchor with { Id = 25, Points = [new CMULogPoint(8, 20, 20, "Sam", who)] },
            other with { Id = 27, Points = [new CMULogPoint(7, 25, 20, "Lee", null)] }, anchor], tracks, false);
        Assert.That(replay.Cues.Select(c => c.Id), Is.EqualTo(new[] { 19, 20, 21 }));
        Assert.That(replay.Cues[^1].Message, Is.EqualTo("help"));
        Assert.That(replay.Cues[^1].Cells, Is.EqualTo(new ushort[] { 25 }));
    }

    [Test]
    public async Task FollowHoldsPositionAndZoomThroughGapsWithoutInventingMovement()
    {
        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap(CMUIncidentReplay.MapWidth);
            view.SetEvent(new SharedAdminLog(2, LogType.Chat, LogImpact.Low, DateTime.UtcNow, "test", [],
                [new(7, 20, 20, "", null)]));
            view.StartMotion([new(20, "bot", "CMUMedibot", null,
                [new(0, 256, 256, 0, false), new(1000, 320, 256, 0, false)])]);
            view.Seek(0, null, 20);
            var center = view.ViewCenter;
            Assert.That(view.FollowingInFrame);
            view.Seek(500, null, 20);
            Assert.That(view.ViewCenter, Is.EqualTo(center));
            Assert.That(view.ViewSize, Is.EqualTo(9));
            Assert.That(view.FollowingInFrame, Is.False);
            Assert.That(view.HasMoreMotion(1) && view.HasMoreMotion(-1));
            view.Seek(1000, null, 20);
            Assert.That(view.ViewCenter, Is.EqualTo(center + new Vector2(2, 0)));
            view.Seek(1000, null, 0);
            Assert.That(view.ViewSize, Is.EqualTo(15));
        });
    }

    [Test]
    public async Task DoorsAndWallsChangeInPlaceAndRewind()
    {
        var time = DateTime.UtcNow;
        var point = new CMULogPoint(7, 20, 20, "", null);
        var closed = new CMUIncidentScene("Room", ["CMFloorSteel"], Enumerable.Repeat((byte) 1, 81).ToArray(),
            [new("CMAirlock", "door", CMUSceneKind.Door), new("CMWallMetalAlmayer", "wall", CMUSceneKind.Wall)],
            [40, 0, 41, 1], false);
        var open = closed with
        {
            Symbols = [closed.Symbols[0] with { Kind = CMUSceneKind.OpenDoor }], Objects = [40, 0], Tiles = new byte[81],
        };
        var timed = CMUIncidentSceneSystem.TimedFixtures(
            [(time.AddSeconds(-10), closed), (time, open), (time.AddSeconds(1), closed)], time, open);
        var scene = Content.Server.Administration.Logs.AdminLogsEui.ComposeScene(point, [new(point, timed, null, true)]);
        Assert.That(scene.Fixtures, Has.Length.EqualTo(3));
        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap(CMUIncidentReplay.MapWidth);
            view.SetEvent(new SharedAdminLog(2, LogType.Chat, LogImpact.Low, time, "test", [], [point]));
            view.SetScene(scene);
            view.StartMotion([]);
            const int middle = CMUIncidentReplay.MapWidth * CMUIncidentReplay.MapRadius + CMUIncidentReplay.MapRadius;
            view.Seek(-1, null, 0);
            Assert.That(view.TileAt(middle).Floor, Is.EqualTo("CMFloorSteel"));
            var door = view.PreviewAt(middle);
            var wall = view.PreviewAt(middle + 1);
            Assert.That(CEntMan.EntityExists(door) && CEntMan.EntityExists(wall));
            view.Seek(0, null, 0);
            Assert.That(view.TileAt(middle).Floor, Is.Null);
            var opened = view.PreviewAt(middle);
            Assert.That(opened, Is.Not.EqualTo(door));
            Assert.That(CEntMan.EntityExists(opened));
            Assert.That(view.PreviewAt(middle + 1), Is.EqualTo(default(EntityUid)));
            view.Seek(1000, null, 0);
            Assert.That(view.PreviewAt(middle), Is.EqualTo(door));
            Assert.That(view.PreviewAt(middle + 1), Is.EqualTo(wall));
            Assert.That(view.TileAt(middle).Floor, Is.EqualTo("CMFloorSteel"));
            view.Seek(999, null, 0);
            Assert.That(view.PreviewAt(middle), Is.EqualTo(opened));
        });
    }

    [Test]
    public async Task MovingSpriteUsesReplayTimeForPauseReverseAndPageChanges()
    {
        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap();
            var log = new SharedAdminLog(2, LogType.Chat, LogImpact.Low, DateTime.UtcNow, "test", [],
                [new(7, 20, 20, "", null)]);
            var bot = new CMUReplayTrack(20, "bot", "CMUMedibot", null,
                [new(0, 128, 128, 0, false), new(200, 144, 128, 0, false), new(400, 144, 128, 0, false)]);
            view.SetEvent(log);
            view.StartMotion([bot]);
            view.Seek(150, null, 0);
            var sprite = CEntMan.GetComponent<SpriteComponent>(view.PreviewAt(40));
            Assert.That(sprite["moving"].Visible);
            Assert.That(sprite["moving"].AutoAnimated, Is.False);
            Assert.That(sprite["moving"].AnimationFrame, Is.EqualTo(1));
            view.Seek(250, null, 0);
            Assert.That(sprite["moving"].Visible, Is.False);
            Assert.That(sprite["base"].Visible);
            view.Seek(50, null, 0);
            Assert.That(sprite["moving"].AnimationFrame, Is.Zero);
            using var next = new CMUIncidentMap();
            next.SetEvent(log);
            next.StartMotion([bot with { Samples = bot.Samples.Select(p =>
                p with { Millis = (short) (p.Millis - 100) }).ToArray() }], center: 100);
            next.Seek(50, null, 0);
            Assert.That(CEntMan.GetComponent<SpriteComponent>(next.PreviewAt(40))["moving"].AnimationFrame, Is.EqualTo(1));
        });
    }

    [Test]
    public void MovementFollowsRecordedCornersAndPreservesActionTiming()
    {
        var now = DateTime.UtcNow;
        var log = new SharedAdminLog(1, LogType.Chat, LogImpact.Low, now, "turn", [], [new(7, 20, 20, "", null)]);
        var person = new CMUIncidentSceneSystem.MotionPoint(500, 7, new(20, 20), 0,
            false, "Sam", "CMMobHuman", "AppearanceCMUHuman", Progress: 50);
        CMUIncidentSceneSystem.MotionFrame[] frames =
        [
            new(now, [person]),
            new(now.AddMilliseconds(100), [], Poses: [new(500, 7, new(20.5f, 20), 64, false)]),
            new(now.AddMilliseconds(200), [person with { Position = new(20.5f, 20.5f), Progress = 150 }]),
            new(now.AddMilliseconds(600), [], Poses: [new(500, 7, new(21, 21), 128, false)]),
            new(now.AddMilliseconds(1000), [person]),
        ];
        var samples = CMUIncidentSceneSystem.BuildTracks(frames, log, out _).Single().Samples;
        Assert.That(samples.Select(p => p.Millis), Is.EqualTo(new[] { 0, 100, 200, 1000 }));
        Assert.That(CMUIncidentMap.Sample(samples, 100, out var corner, out var pose));
        Assert.That(corner, Is.EqualTo(new Vector2(4.5f, 4f)));
        Assert.That(pose.Facing, Is.EqualTo(64));
        Assert.That(pose.Progress, Is.EqualTo(100));
        Assert.That(CMUIncidentMap.Sample(samples, 150, out var point, out _));
        Assert.That(point, Is.EqualTo(new Vector2(4.5f, 4.25f)));
        Assert.That(CMUIncidentMap.Sample(samples, 600, out _, out _), Is.False);
    }

    [Test]
    public async Task RoundArchiveRestoresTimedHandsAndFlightAcrossMinutes()
    {
        // The server is also sampling the real test map. Keep the two synthetic frames
        // outside that interval so unrelated vehicles cannot change the expected sample count.
        var now = DateTime.UtcNow.AddMinutes(10);
        Task<CMUIncidentSceneSystem.MotionFrame[]> saved = null!;
        await Server.WaitAssertion(() =>
        {
            var system = Server.System<CMUIncidentSceneSystem>();
            var person = new CMUIncidentSceneSystem.MotionPoint(500, 7, new Vector2(20.25f, 20.5f), 4,
                false, "Sam", "CMMobHuman", "AppearanceCMUHuman", [new("left", "CMWirecutter", null, 0)], 54,
                Body: new(0, [new(HumanoidVisualLayers.RLeg, true, false, 10, 0, 42)]),
                Radio: new("Headset", false, "Medical", "Command"));
            system.RecordMotion(_ticker.RoundId, new(now, [person], [
                new(23, 7, now, new(20, 20), "bullet"),
                new(23, 7, now.AddMilliseconds(30), new(20.75f, 20), "bullet", 64),
                new(24, 3, now, new(20, 20), "wrong map")],
                [
                    new(500, now, new(1, 0, CMUChatKind.Whisper, "h...p", null, null)),
                    new(501, now, new(2, 0, CMUChatKind.Radio, "private", "Command", null)),
                ]));
            system.RecordMotion(_ticker.RoundId, new(now.AddMilliseconds(200), [person with { Hands = [], Progress = 0, Body = null, Radio = null }]));
            system.RecordMotion(_ticker.RoundId, new(now.AddHours(2), [person]));
            saved = system.ReplayFrames(_ticker.RoundId, now, CancellationToken.None);
        });
        var frames = await saved.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.That(frames.Length, Is.EqualTo(2));
        var window = new CMUReplayWindow(0, -6000, 6000, new(7, 20, 20, "", null), null, null, false);
        Assert.That(CMUIncidentSceneSystem.BuildListening(frames, now, window, 0), Is.Null);
        var heard = CMUIncidentSceneSystem.BuildListening(frames, now, window, 500)!;
        Assert.That(heard.Lines.Single().Text, Is.EqualTo("h...p"));
        Assert.That(heard.Radios.First().Radio!.Muted, Is.EqualTo("Command"));
        Assert.That(heard.Radios.Last().Radio, Is.Null);
        var history = new CMUReplayPanel.Transcript();
        history.Merge(heard);
        history.Merge(heard);
        Assert.That(history.Lines, Has.Count.EqualTo(1));
        Assert.That(frames[0].People[0].Position, Is.EqualTo(new Vector2(20.25f, 20.5f)));
        var point = new CMULogPoint(7, 20, 20, "Sam", null);
        var log = new SharedAdminLog(5, LogType.Pickup, LogImpact.Low, now, "item", [], [point]);
        var tracks = CMUIncidentSceneSystem.BuildTracks(frames, log, out var limited);
        Assert.That(limited, Is.False);
        Assert.That(tracks.Single().Samples[0].Progress, Is.EqualTo(54));
        Assert.That(tracks.Single().Hands![0].Items.Single().Prototype, Is.EqualTo("CMWirecutter"));
        Assert.That(tracks.Single().Hands![1].Items, Is.Empty);
        Assert.That(tracks.Single().Bodies![0].Body!.Parts.Single().Bandaged, Is.True);
        Assert.That(tracks.Single().Bodies![1].Body, Is.Null);
        var flight = CMUIncidentSceneSystem.BuildFlights(frames, point, now, out limited).Single();
        Assert.That(flight.Samples.Select(s => s.Millis), Is.EqualTo(new[] { 0, 30 }));
        Assert.That(flight.Samples[1].X - flight.Samples[0].X, Is.EqualTo(24));
        Assert.That(flight.Samples[1].Facing, Is.EqualTo(64));
        var archived = AdminLogManager.ReplayRange(now, long.MinValue, now.AddMinutes(-150), now.AddHours(2));
        Assert.That(archived.Center, Is.EqualTo(-9000000));
        Assert.That(archived.At, Is.EqualTo(now.AddMinutes(-150)));
        var latest = AdminLogManager.ReplayRange(now, long.MaxValue, now.AddMinutes(-150), now.AddHours(2));
        Assert.That(latest.Center, Is.EqualTo(7200000));
        Assert.That(Content.Server.Administration.Logs.AdminLogsEui.ReplayOrigin(point with { X = 4 },
            frames, now, 500).X, Is.EqualTo(20));
    }

    [Test]
    public async Task GratesCablesAndVehiclesArePartOfTheScene()
    {
        var map = await Pair.CreateTestMap();
        CMUIncidentScene scene = null!;
        CMULogPoint origin = default;
        CMUReplayTrack truckTrack = null!;
        await Server.WaitAssertion(() =>
        {
            var grate = SSpawnAtPosition("RMCGrate", map.GridCoords);
            SSpawnAtPosition("RMCCableBlue", map.GridCoords);
            var truck = SSpawnAtPosition("AU14VehicleCivTruck", map.GridCoords);
            var exit = SSpawnAtPosition("VehicleExitArea", map.GridCoords);
            var transform = Server.System<SharedTransformSystem>();
            var pos = transform.GetMapCoordinates(grate);
            origin = new CMULogPoint((int) pos.MapId, (int) MathF.Floor(pos.X), (int) MathF.Floor(pos.Y), "road", null);
            var system = Server.System<CMUIncidentSceneSystem>();
            scene = system.Capture(origin);
            Assert.That(scene.Symbols.Select(s => s.Prototype), Does.Contain("RMCGrate").And.Contain("RMCCableBlue"));
            var now = DateTime.UtcNow;
            var first = system.CaptureMotion(now);
            Assert.That(first.People.Any(p => p.Key == SEntMan.GetNetEntity(exit).Id), Is.False);
            Assert.That(scene.Symbols.Any(s => s.Prototype == "VehicleExitArea"), Is.False);
            var track = first.People.Single(p => p.Key == SEntMan.GetNetEntity(truck).Id);
            Assert.That(track.Vehicle, Is.True);
            Assert.That(scene.Actors!.Any(a => a.Track == track.Key), Is.True);
            transform.SetWorldPosition(truck, pos.Position + Vector2.UnitX);
            var second = system.CaptureMotion(now.AddMilliseconds(200));
            Assert.That(second.People.Single(p => p.Key == track.Key).Position.X, Is.EqualTo(pos.X + 1).Within(0.01f));
            var anchor = new SharedAdminLog(2, LogType.Chat, LogImpact.Low, now, "road", [], [origin]);
            truckTrack = CMUIncidentSceneSystem.BuildTracks([first, second], anchor, out _,
                radius: CMUIncidentReplay.MapRadius).Single(t => t.Key == track.Key);
            Assert.That(truckTrack.Vehicle, Is.True);
        });
        var combined = Content.Server.Administration.Logs.AdminLogsEui.ComposeScene(origin, [new(origin, scene, 0)]);
        const int width = CMUIncidentReplay.MapWidth;
        const int adjacent = width * width / 2 + 1;
        Assert.That(combined.Tiles.Length, Is.EqualTo(width * width));
        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap(width);
            view.SetEvent(new SharedAdminLog(2, LogType.Chat, LogImpact.Low, DateTime.UtcNow, "road", [], [origin]));
            view.SetScene(combined);
            Assert.That(view.PlacedCount, Is.GreaterThanOrEqualTo(3));
            var count = view.PlacedCount;
            view.StartMotion([truckTrack]);
            view.Seek(200, null, truckTrack.Key);
            Assert.That(view.FollowingInFrame, Is.True);
            Assert.That(view.PlacedCount, Is.EqualTo(count), "The moving truck replaces the stationary snapshot.");
            var sample = truckTrack.Samples[^1];
            var front = new Vector2(sample.X, sample.Y) / 32f + Vector2.UnitY * 1.1f;
            Assert.That(view.TrackAt(front), Is.EqualTo(truckTrack.Key), "Clicking the hull selects the moving vehicle.");
            var moved = view.PreviewAt(adjacent);
            Assert.That(CEntMan.GetComponent<MetaDataComponent>(moved).EntityPrototype?.ID, Is.EqualTo("AU14VehicleCivTruck"));
            view.Seek(0, null, 0);
            Assert.That(view.PreviewAt(adjacent), Is.Not.EqualTo(moved));
            Assert.That(view.TrackAt(new Vector2(1, 1)), Is.Zero);
            view.Zoom(1);
            Assert.That(view.ViewSize, Is.EqualTo(13));
            view.PanTo(new Vector2(100f, -100f));
            Assert.That(view.Pan, Is.EqualTo(new Vector2(20.5f, 6.5f)));
            view.SetZoom(CMUIncidentReplay.MapWidth);
            Assert.That(view.ViewSize, Is.EqualTo(27));
            view.SetZoom(0);
            Assert.That(view.ViewSize, Is.EqualTo(15));
        });
    }

    [Test]
    public async Task ReplayRestoresWoundsTreatmentsAndMissingLimbs()
    {
        var map = await Pair.CreateTestMap();
        CMUIncidentScene scene = null!;
        CMUReplayTrack track = null!;
        SharedAdminLog log = default;
        await Server.WaitAssertion(() =>
        {
            var patient = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var system = Server.System<CMUIncidentSceneSystem>();
            var pos = Server.System<SharedTransformSystem>().GetMapCoordinates(patient);
            var origin = new CMULogPoint((int) pos.MapId, (int) MathF.Floor(pos.X), (int) MathF.Floor(pos.Y), "Sam", null);
            var now = DateTime.UtcNow;
            log = new SharedAdminLog(5, LogType.BulletHit, LogImpact.Extreme, now, "hit", [], [origin]);

            var before = system.CaptureMotion(now.AddMilliseconds(-200));
            var live = SEntMan.EnsureComponent<CMUMedicalOverlayVisualsComponent>(patient);
            live.Parts.Add(new(HumanoidVisualLayers.LArm, false, false, 20, 10, 17));
            var injured = system.CaptureMotion(now);
            live.Parts[0] = live.Parts[0] with { Bandaged = true, Splinted = true };
            scene = system.Capture(origin);
            var treated = system.CaptureMotion(now.AddMilliseconds(200));
            live.Parts.Clear();

            var index = Server.System<CMUMedicalBodyIndexSystem>();
            Assert.That(index.TryGetBodyPart(patient, new(BodyPartType.Arm, BodyPartSymmetry.Left), out var arm));
            var sever = new BodyPartSeverAttemptEvent(patient, arm, BodyPartType.Arm);
            SEntMan.EventBus.RaiseLocalEvent(arm, ref sever, broadcast: true);
            var lost = system.CaptureMotion(now.AddMilliseconds(400));
            track = CMUIncidentSceneSystem.BuildTracks([before, injured, treated, lost], log, out _)
                .Single(t => t.Key == SEntMan.GetNetEntity(patient).Id);
            Assert.That(track.Bodies, Has.Length.EqualTo(4));
            Assert.That(track.Bodies![0].Body, Is.Null);
            Assert.That(track.Bodies[1].Body!.Parts.Single().Bandaged, Is.False);
            Assert.That(track.Bodies[2].Body!.Parts.Single().Splinted, Is.True);
            Assert.That(track.Bodies[3].Body!.IsMissing(HumanoidVisualLayers.LArm), Is.True);
            Assert.That(track.Bodies[3].Body!.IsMissing(HumanoidVisualLayers.LHand), Is.True);
            var json = JsonSerializer.Serialize(scene);
            scene = JsonSerializer.Deserialize<CMUIncidentScene>(json)!;
        });

        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap();
            view.SetEvent(log);
            view.SetScene(scene);
            var doll = view.PreviewAt(40);
            var sprites = Client.System<SpriteSystem>();
            bool HasLayer(string key) => sprites.LayerMapTryGet(doll, key, out _, false);
            bool HasLimb(HumanoidVisualLayers part)
            {
                Assert.That(sprites.LayerMapTryGet(doll, part, out var index, false));
                Assert.That(sprites.TryGetLayer(doll, index, out var layer, false));
                return !layer!.State.Equals(RSI.StateId.Invalid);
            }

            const string bandage = "cmu-medical-treatment-Bandage-LArm";
            const string splint = "cmu-medical-treatment-Splint-LArm";
            const string wound = "cmu-medical-damage-Brute-LArm";
            const string burn = "cmu-medical-damage-Burn-LArm";
            Assert.That(HasLayer(bandage) && HasLayer(splint));
            view.StartMotion([track], sceneAt: 200);
            view.Seek(0, null, 0);
            Assert.That(HasLayer(wound) && HasLayer(burn));
            Assert.That(HasLayer(bandage) || HasLayer(splint), Is.False);
            view.Seek(200, null, 0);
            Assert.That(HasLayer(bandage) && HasLayer(splint));
            view.Seek(400, null, 0);
            Assert.That(HasLimb(HumanoidVisualLayers.LArm) || HasLimb(HumanoidVisualLayers.LHand), Is.False);
            Assert.That(HasLimb(HumanoidVisualLayers.RArm));
            Assert.That(HasLayer(wound) || HasLayer(bandage) || HasLayer(splint), Is.False);
            view.Seek(-200, null, 0);
            Assert.That(HasLimb(HumanoidVisualLayers.LArm) && HasLimb(HumanoidVisualLayers.LHand));
            Assert.That(HasLayer(wound) || HasLayer(burn) || HasLayer(bandage) || HasLayer(splint), Is.False);
        });
    }

    [Test]
    public async Task ReplaySpeechAndDamageUseStructuredLogFields()
    {
        var map = await Pair.CreateTestMap();
        var marker = Guid.NewGuid();
        await Server.WaitPost(() =>
        {
            var person = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var item = SSpawnAtPosition("CMWirecutter", map.GridCoords);
            var text = "Hold fire!";
            var recipient = "unrelated";
            FixedPoint2 amount = 7;
            _logs.Add(LogType.Chat, LogImpact.Low, $"Say from {person:user} as {marker}: {text:spoken}. | Heard by: {recipient:listeners}");
            var radio = new CMULogSpeech("Incoming!", "Incoming!", Channel: "Medical", Accent: "#48FFF4");
            _logs.Add(LogType.Chat, LogImpact.Low, $"Radio message from {person:user} as {marker} on Medical in Common: {radio:spoken}");
            var emote = new CMULogSpeech("screams!", "AAAA!!!", Content.Shared.CMU14.Chat.CMURunechatStyles.Scream);
            _logs.Add(LogType.Chat, LogImpact.Low, $"Emote from {person:user} as {marker}: {emote:spoken}");
            _logs.Add(LogType.Chat, LogImpact.Low, $"LOOC from {person:user} as {marker}: {text:spoken}");
            _logs.Add(LogType.MeleeHit, LogImpact.Medium, $"{person:actor} hit {person:subject} with {item:tool} for {amount:damage} {marker}");
        });
        var logs = await _logs.CurrentRoundLogs(new LogFilter { Round = _ticker.RoundId, Search = marker.ToString() });
        var replay = Content.Server.Administration.Logs.AdminLogsEui.BuildReplay(logs[0], logs, [], false);
        Assert.That(replay.Cues.Single(c => c.Chat == CMUChatKind.Say).Speech?.Text, Is.EqualTo("Hold fire!"));
        var call = replay.Cues.Single(c => c.Chat == CMUChatKind.Radio);
        Assert.That(call.Speech?.Channel, Is.EqualTo("Medical"));
        Assert.That(call.Speech?.Text, Is.EqualTo("Incoming!"));
        var cry = replay.Cues.Single(c => c.Chat == CMUChatKind.Emote);
        Assert.That(cry.Message, Does.EndWith("screams!"));
        Assert.That(cry.Speech?.Text, Is.EqualTo("AAAA!!!"));
        Assert.That(cry.Speech?.Style, Is.EqualTo(Content.Shared.CMU14.Chat.CMURunechatStyles.Scream));
        Assert.That(replay.Cues.Single(c => c.Message.StartsWith("LOOC")).Speech, Is.Null);
        Assert.That(replay.Cues.Any(c => c.Message.Contains("unrelated")), Is.False);
        var hit = replay.Cues.Single(c => c.Type == LogType.MeleeHit);
        Assert.That(hit.Damage, Is.EqualTo(7));
        Assert.That(hit.Tool, Is.Not.Empty);
        Assert.That(hit.Target, Is.EqualTo(40));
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

    [Test]
    public async Task GroundItemsAppearAndLeaveOnPickupEvenWithoutAnotherLog()
    {
        var map = await Pair.CreateTestMap();
        CMUFloorItem[] items = [];
        CMULogPoint origin = default;
        await Server.WaitAssertion(() =>
        {
            var recorder = Server.System<CMUIncidentSceneSystem>();
            var now = DateTime.UtcNow.AddSeconds(1);
            var item = SSpawnAtPosition("CMWirecutter", map.GridCoords);
            var position = Server.System<SharedTransformSystem>().GetMapCoordinates(item);
            origin = new((int) position.MapId, (int) MathF.Floor(position.X), (int) MathF.Floor(position.Y), "", null);
            recorder.FlushGround(now);
            var bag = SSpawnAtPosition(null, map.GridCoords);
            var containers = Server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(item, containers.EnsureContainer<Container>(bag, "bag")));
            recorder.FlushGround(now.AddMilliseconds(500));
            items = recorder.GroundAt(_ticker.RoundId, origin, now, out var limited)!;
            Assert.That(limited, Is.False);
            var gear = items.Single(entry => entry.Prototype == "CMWirecutter");
            Assert.That(gear.Start, Is.Zero);
            Assert.That(gear.End, Is.EqualTo(500));
        });
        await Client.WaitAssertion(() =>
        {
            using var view = new CMUIncidentMap(CMUIncidentReplay.MapWidth);
            view.SetEvent(new SharedAdminLog(20, LogType.Drop, LogImpact.Low, DateTime.UtcNow, "dropped", [], [origin]));
            view.StartMotion([]);
            view.SetGround(items);
            var item = items.Single(entry => entry.Prototype == "CMWirecutter");
            var cell = item.X / 32 + item.Y / 32 * CMUIncidentReplay.MapWidth;
            view.Seek(-1, null, 0);
            Assert.That(view.DescribeCell(cell), Does.Not.Contain(item.Name));
            view.Seek(0, null, 0);
            Assert.That(view.DescribeCell(cell), Does.Contain(item.Name));
            view.Seek(500, null, 0);
            Assert.That(view.DescribeCell(cell), Does.Not.Contain(item.Name));
            view.Seek(250, null, 0);
            Assert.That(view.DescribeCell(cell), Does.Contain(item.Name));
        });
    }

    [Test]
    public void DenseScenePreservesEveryWallAndEveryLayerAcrossAllNineRooms()
    {
        var origin = new CMULogPoint(1, 0, 0, "", null);
        var parts = new List<Content.Server.Administration.Logs.AdminLogsEui.Scenery>();
        for (var x = -1; x <= 1; x++)
        for (var y = -1; y <= 1; y++)
        {
            var symbols = Enumerable.Range(0, 200).Select(i =>
                new CMUSceneSymbol($"part{x},{y},{i}", "wall", CMUSceneKind.Wall)).ToArray();
            var objects = Enumerable.Range(0, symbols.Length).SelectMany(i => new byte[] { (byte) (i % 81), (byte) i }).ToArray();
            parts.Add(new(origin with { X = x * 9, Y = y * 9 },
                new("room", [], new byte[81], symbols, objects, false), null));
        }
        var scene = Content.Server.Administration.Logs.AdminLogsEui.ComposeScene(origin, parts);
        Assert.That(scene.Truncated, Is.False);
        Assert.That(scene.Coverage, Is.All.True);
        Assert.That(scene.Objects.Length, Is.EqualTo(3600));
        Assert.That(scene.Symbols[scene.SymbolAt(1799)].Prototype, Is.EqualTo("part1,1,199"));
        Assert.That(Enumerable.Range(0, 1800).Select(scene.CellAt).Distinct().Count(), Is.EqualTo(729));
    }

    [Test]
    public void DeliveredChatUsesTheListenersWordsAndExcludesPrivateChannels()
    {
        var message = new ChatMessage(ChatChannel.Radio, "original", "[bold]Jones[/bold] whispers h...p", default, null,
            display: new ChatDisplayMetadata(ChatDisplayKind.Radio, channelLabel: "Medical"));
        Assert.That(CMUIncidentSceneSystem.TryFormatDelivery(message, 42, out var line));
        Assert.That(line.Channel, Is.EqualTo("Medical"));
        Assert.That(line.Text, Is.EqualTo("Jones whispers h...p"));
        message.Channel = ChatChannel.Whisper;
        Assert.That(CMUIncidentSceneSystem.TryFormatDelivery(message, 43, out line));
        Assert.That(line.Kind, Is.EqualTo(CMUChatKind.Whisper));
        foreach (var channel in new[] { ChatChannel.Dead, ChatChannel.Admin, ChatChannel.OOC, ChatChannel.LOOC })
        {
            message.Channel = channel;
            Assert.That(CMUIncidentSceneSystem.TryFormatDelivery(message, 44, out _), Is.False);
        }
    }

    [Test]
    public void AdjacentMovementPagesInterpolateTheSamePositionAtTheBoundary()
    {
        var time = DateTime.UtcNow;
        var origin = new CMULogPoint(2, 5, 5, "", null);
        var anchor = new SharedAdminLog(1, LogType.Drop, LogImpact.Low, time, "test", [], [origin]);
        var actor = new CMUIncidentSceneSystem.MotionPoint(5, 2, new Vector2(5, 5), 0, false, "Sam", "CMMobHuman", null);
        CMUIncidentSceneSystem.MotionFrame[] frames =
        [
            new(time.AddMilliseconds(5960), [actor]),
            new(time.AddMilliseconds(6160), [actor with { Position = new Vector2(6, 5) }]),
        ];
        var earlier = CMUIncidentSceneSystem.BuildTracks(frames, anchor, out _);
        var later = CMUIncidentSceneSystem.BuildTracks(frames, anchor with { Date = time.AddSeconds(12) }, out _);
        Assert.That(CMUIncidentMap.Sample(earlier.Single().Samples, 6000, out var before, out _));
        Assert.That(CMUIncidentMap.Sample(later.Single().Samples, -6000, out var after, out _));
        Assert.That(before, Is.EqualTo(after));
        Assert.That(before.X, Is.EqualTo(4.2f).Within(0.01f));
    }

    [Test]
    public async Task MapHistorySurvivesSparsePagesAndRecordsFloorLayers()
    {
        var map = await Pair.CreateTestMap();
        CMUIncidentScene covered = null!;
        CMUIncidentScene exposed = null!;
        CMULogPoint origin = default;
        await Server.WaitAssertion(() =>
        {
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();
            var maps = Server.System<SharedMapSystem>();
            var recorder = Server.System<CMUIncidentSceneSystem>();
            var start = new Vector2i(102, -172);
            for (var dx = 0; dx < 4; dx++)
                maps.SetTile(map.Grid, start + new Vector2i(dx, 0), new Tile(tiles["CMFloorSteel"].TileId));
            var local = maps.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, start);
            var pos = maps.GridTileToWorld(map.Grid.Owner, map.Grid.Comp, start);
            origin = new((int) pos.MapId, (int) MathF.Floor(pos.X), (int) MathF.Floor(pos.Y), "", null);
            SSpawnAtPosition("GasPipeStraight", local);
            SSpawnAtPosition("GasVentPump", local.Offset(Vector2.UnitX));
            var wall = SSpawnAtPosition("CMWallMetalAlmayer", local.Offset(2 * Vector2.UnitX));
            var crate = SSpawnAtPosition("CrateGenericSteel", local.Offset(3 * Vector2.UnitX));
            var first = DateTime.UtcNow.AddSeconds(4);
            recorder.FlushGround(first);
            for (var i = 0; i < 50; i++)
                recorder.SampleTerrain(first);
            Assert.That(recorder.HasTerrain(_ticker.RoundId, origin, first), Is.True,
                "A map area without actors or events must still be recorded.");
            Assert.That(recorder.HasTerrain(_ticker.RoundId, origin, first.AddSeconds(-1)), Is.False);
            var ground = recorder.GroundAt(_ticker.RoundId, origin, first, out _);
            Assert.That(ground!.Any(item => item.Prototype == "CrateGenericSteel"), Is.True);
            Assert.That(ground!.Any(item => item.Prototype is "GasPipeStraight" or "GasVentPump"), Is.False,
                "Installed pipes must never reappear as loose items above the floor.");
            SEntMan.DeleteEntity(crate);
            recorder.FlushGround(first.AddMilliseconds(500));
            Assert.That(recorder.GroundAt(_ticker.RoundId, origin, first, out _)!
                .Single(item => item.Prototype == "CrateGenericSteel").End, Is.EqualTo(500));

            CMUIncidentScene At(DateTime at, bool log)
            {
                var parts = new List<Content.Server.Administration.Logs.AdminLogsEui.Scenery>();
                if (log)
                    parts.Add(new(origin, new("partial", [], new byte[81], [], [], false), 0));
                recorder.AddTerrain(_ticker.RoundId, origin, at, parts);
                return Content.Server.Administration.Logs.AdminLogsEui.ComposeScene(origin, parts, true);
            }

            covered = At(first, true);
            Assert.That(covered.Symbols.Single(s => s.Prototype == "GasPipeStraight").Kind, Is.EqualTo(CMUSceneKind.Subfloor));
            Assert.That(covered.Symbols.Single(s => s.Prototype == "GasVentPump").Kind, Is.EqualTo(CMUSceneKind.Subfloor));
            Assert.That(covered.Symbols.Any(s => s.Prototype == "CMWallMetalAlmayer"));
            Assert.That(At(first.AddSeconds(10), false).Symbols, Is.EqualTo(covered.Symbols));
            SEntMan.DeleteEntity(wall);
            maps.SetTile(map.Grid, start, new Tile(tiles["Plating"].TileId));
            var second = first.AddSeconds(15);
            for (var i = 0; i < 20; i++)
                recorder.SampleTerrain(second);
            exposed = At(second, false);
            Assert.That(exposed.Symbols.Single(s => s.Prototype == "GasPipeStraight").Kind, Is.Not.EqualTo(CMUSceneKind.Subfloor));
            Assert.That(exposed.Symbols.Any(s => s.Prototype == "CMWallMetalAlmayer"), Is.False);
            Assert.That(At(first, false).Symbols, Is.EqualTo(covered.Symbols), "A later change must not rewrite the past.");
        });

        await Client.WaitAssertion(() =>
        {
            const int center = CMUIncidentReplay.MapWidth * CMUIncidentReplay.MapRadius + CMUIncidentReplay.MapRadius;
            var log = new SharedAdminLog(2, LogType.Drop, LogImpact.Low, DateTime.UtcNow, "layer", [], [origin]);
            using var view = new CMUIncidentMap(CMUIncidentReplay.MapWidth);
            view.SetEvent(log);
            view.SetScene(covered);
            var pipe = view.PreviewAt(center);
            var vent = view.PreviewAt(center + 1);
            Assert.That(CEntMan.EntityExists(pipe) && CEntMan.EntityExists(vent));
            Assert.That(view.UtilityVisible(pipe), Is.False);
            Assert.That(view.UtilityVisible(vent), Is.True, "The surface grille remains visible.");
            view.ShowSubfloor = true;
            Assert.That(view.UtilityVisible(pipe), Is.True);
            view.ShowSubfloor = false;
            Assert.That(view.UtilityVisible(pipe), Is.False);
            view.SetEvent(log);
            view.SetScene(exposed);
            Assert.That(view.UtilityVisible(view.PreviewAt(center)), Is.True);
        });
    }

    [Test]
    public void KeyActionsGroupBurstsWithoutMixingVictimsOrDiscardingEvents()
    {
        CMUReplayCue[] cues =
        [
            new(1, -900, LogType.BulletHit, LogImpact.High, "past", [3], Damage: 50, TargetTrack: 9),
            new(2, -300, LogType.RMCGunShot, LogImpact.High, "shot", [3], Actor: 4),
            new(3, -200, LogType.BulletHit, LogImpact.High, "hit", [3], Damage: 4, TargetTrack: 9),
            new(4, -100, LogType.BulletHit, LogImpact.High, "hit", [3], Damage: 6, TargetTrack: 9),
            new(5, -90, LogType.Damaged, LogImpact.High, "hit", [3], Damage: 7, TargetTrack: 8),
            new(6, -40, LogType.Drop, LogImpact.Low, "drop", [4], Actor: 2),
            new(7, 100, LogType.Damaged, LogImpact.High, "future", [3], Damage: 80, TargetTrack: 9),
        ];
        var groups = new Dictionary<int, (CMUReplayCue Cue, float Total, int Hits)>();
        var selected = new List<CMUReplayCue>();
        CMUIncidentMap.SelectActions(cues, 0, 9, groups, [], selected);
        Assert.That(CMUIncidentMap.BusyFight(cues, 0), Is.True);
        Assert.That(CMUIncidentMap.BusyFight(cues, -150), Is.False);
        Assert.That(groups[9].Total, Is.EqualTo(10));
        Assert.That(groups[9].Hits, Is.EqualTo(2));
        Assert.That(groups[8].Total, Is.EqualTo(7));
        Assert.That(selected.Select(c => c.Id), Is.EqualTo(new[] { 4, 5, 6 }));
        CMUIncidentMap.SelectActions(cues, -150, 9, groups, [], selected);
        Assert.That(groups[9].Total, Is.EqualTo(54));
        Assert.That(cues, Has.Length.EqualTo(7));
    }

}

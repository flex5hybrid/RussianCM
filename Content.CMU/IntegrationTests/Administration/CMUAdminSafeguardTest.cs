using System.Numerics;
using Robust.Shared.Maths;
using Robust.Client.UserInterface;
using System.Linq;
using System.Text.Json;
using Content.Client.Administration.UI.CustomControls;
using Content.Client.Administration.UI.Logs;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Logs;
using Content.Server.CMU14.Medical;
using Content.Server.CMU14.HelpRelay.AHelp;
using Robust.Shared.Network;
using Content.Shared._RMC14.Medical.Unrevivable;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared.Administration.Logs;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.CMU14.Medical;
using Content.Shared.CMU14.Threats.Mobs.Biomorph;
using Content.Shared.Database;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Morgue;
using Content.Shared.Storage.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.CMU14.Administration;

[TestFixture]
public sealed class CMUAdminSafeguardTest : GameTest
{
    [Test]
    public async Task SealedToolsWorkOnceOnLivingSubjects()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var experiments = Server.System<CMUExperimentSystem>();
            var user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var other = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var item = SSpawnAtPosition("AU14BiomorphCounteragentSyringe", map.GridCoords);
            Assert.That(SEntMan.HasComponent<InjectorComponent>(item));
            foreach (var id in new[] { "AU14BiomorphVenomSyringe", "AU14WeYuBloodburstingHypospray" })
            {
                var tool = SSpawnAtPosition(id, map.GridCoords);
                var target = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                var comp = SEntMan.GetComponent<CMUExperimentComponent>(tool);
                Assert.That(SEntMan.HasComponent<InjectorComponent>(tool), Is.False);
                Assert.That(SEntMan.HasComponent<HyposprayComponent>(tool), Is.False);
                Assert.That(SEntMan.HasComponent<SolutionManagerComponent>(tool), Is.False);
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(tool).EntityDescription, Does.Contain(Loc.GetString("rumc-experiment-living-subject"))); // RuMC edit
                Assert.That(experiments.TryApply((tool, comp), user, item), Is.False);
                Assert.That(experiments.TryApply((tool, comp), user, target), Is.True);
                Assert.That(experiments.TryApply((tool, comp), user, other), Is.False);
                if (comp.Effect == CMUExperimentEffect.Biomorph)
                    Assert.That(SEntMan.HasComponent<BiomorphInfectionComponent>(target));
                else
                    Assert.That(SEntMan.HasComponent<VictimInfectedComponent>(target));
            }
        });
    }

    [Test]
    public async Task CremationProtectsNestedBodiesUntilPermanentDeath()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var machine = SSpawnAtPosition("CMCrematorium", map.GridCoords);
            var body = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var bag = SSpawnAtPosition(null, map.GridCoords);
            var containers = Server.System<SharedContainerSystem>();
            var storage = SEntMan.GetComponent<EntityStorageComponent>(machine);
            Assert.That(containers.Insert(bag, storage.Contents));
            Assert.That(containers.Insert(body, containers.EnsureContainer<Container>(bag, "body")));
            var oven = Server.System<SharedCrematoriumSystem>();
            var states = Server.System<MobStateSystem>();
            Assert.That(oven.Cremate(machine), Is.False);
            states.ChangeMobState(body, MobState.Critical);
            Assert.That(oven.Cremate(machine), Is.False);
            states.ChangeMobState(body, MobState.Dead);
            Assert.That(oven.Cremate(machine), Is.False);
            Server.System<RMCUnrevivableSystem>().MakeUnrevivable(body);
            Assert.That(oven.Cremate(machine), Is.True);
        });
    }

    [Test]
    public async Task ReclaimingDoesNotInflateStaffTotals()
    {
        await Server.WaitAssertion(() =>
        {
            var system = Server.System<CMUTicketSystem>();
            system.Reset();
            var admin = new NetUserId(Guid.NewGuid());
            var player = new NetUserId(Guid.NewGuid());
            system.RecordMessage(player, player, "Test", "help", false, true, DateTime.Now);
            system.TryClaim(player, admin, "Admin");
            system.TryUnclaim(player, admin, "Admin");
            system.TryClaim(player, admin, "Admin");
            system.TryClose(player, admin, "Admin", "Resolved.");
            var scores = system.StaffData().Scores;
            Assert.That(scores.Length, Is.EqualTo(1));
            Assert.That(scores[0].Claims, Is.EqualTo(1));
            Assert.That(scores[0].Resolved, Is.EqualTo(1));
            system.Reset();
            Assert.That(system.StaffData().Scores, Is.Empty);
        });
    }

    [Test]
    public async Task ReviewReflowsWithLongMessagesAndUsesOnlyTheSelectedScene()
    {
        await Client.WaitAssertion(() =>
        {
            using var review = new AdminLogsControl();
            review.SetCurrentRound(4);
            review.SetRoundSpinBox(4);
            var player = Guid.NewGuid();
            review.SetPlayers(new() { [player] = "localhost@LongAccountName" });
            var message = string.Concat(Enumerable.Repeat("Pressure dropped by the west airlock. ", 12));
            var hit = new SharedAdminLog(21, LogType.ExplosiveDepressurization, LogImpact.High, DateTime.UtcNow,
                message, [player], [new CMULogPoint(4, -34, 13, "ship", null)]);
            review.SetLogs([hit]);
            var row = review.LogsContainer.Children.OfType<AdminLogLabel>().Single();
            Assert.That(AdminLogLabel.CMUSummary(message), Is.EqualTo(message));
            Assert.That(AdminLogLabel.DisplayType(hit), Is.EqualTo("Explosive Depressurization"));
            CMUSceneRequest? request = null;
            review.CMURequestScene += value => request = value;
            review.CMUInspect(hit);
            Assert.That(request!.Id, Is.EqualTo(21));
            var map = Find<CMUIncidentMap>(review)!;
            var cells = new byte[CMUIncidentScene.Width * CMUIncidentScene.Width];
            const int center = CMUIncidentScene.Radius * (CMUIncidentScene.Width + 1);
            cells[center + 1] = 1;
            var scene = new CMUIncidentScene("Engineering", ["FloorSteel"], cells,
                [new CMUSceneSymbol("CMWirecutter", "wirecutters", CMUSceneKind.Item)], [center + 1, 0], false);
            review.CMUReceiveScene(new CMUSceneReply(4, 21, scene));
            review.CMUReceiveScene(new CMUSceneReply(4, 20, null));
            Assert.That(map.DescribeCell(center + 1), Does.Contain("wirecutters").And.Contain("-33"));
            foreach (var size in new[] { new Vector2(1480, 840), new Vector2(660, 480), new Vector2(1050, 600) })
            {
                for (var pass = 0; pass < 2; pass++)
                {
                    review.Measure(size);
                    review.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
                }
                Assert.That(review.DesiredSize.X, Is.LessThanOrEqualTo(size.X + 1), $"Overflow at {size}");
                Assert.That(map.Width, Is.GreaterThan(150), $"Map squeezed at {size}");
                Assert.That(map.Height, Is.GreaterThan(150));
                if (size.X > 900)
                    Assert.That(row.Height, Is.GreaterThan(55), "Long rows must gain height");
            }

            Find<Robust.Client.UserInterface.Controls.Button>(review, "CMUFilterToggle")!.Pressed = true;
            Find<Robust.Client.UserInterface.Controls.Button>(review, "CMUAdvanced")!.Pressed = true;
            var compact = new Vector2(660, 480);
            for (var pass = 0; pass < 2; pass++)
            {
                review.Measure(compact);
                review.Arrange(UIBox2.FromDimensions(Vector2.Zero, compact));
            }
            Assert.That(Find<Control>(review, "CMUPlayerPanel")!.Visible, Is.False);
            Assert.That(Find<Control>(review, "CMUTypePanel")!.Visible, Is.True);
            Assert.That(review.TypesContainer.Height, Is.GreaterThan(0));
            Assert.That(review.TypesContainer.Parent!.Height, Is.GreaterThan(40), "The scroll area must fit at least one action");
        });
    }

    private static T? Find<T>(Control control, string? name = null) where T : Control
    {
        if (control is T match && (name == null || control.Name == name))
            return match;
        foreach (var child in control.Children)
        {
            if (Find<T>(child, name) is { } found)
                return found;
        }
        return null;
    }

    [Test]
    public async Task ReplayPagesAcrossMinutesAndIgnoresStaleReplies()
    {
        await Client.WaitAssertion(() =>
        {
            var now = DateTime.UtcNow;
            var origin = new CMULogPoint(3, 20, 10, "Sam", null);
            var hit = new SharedAdminLog(13, LogType.BulletHit, LogImpact.Extreme, now, "hit", [], [origin]);
            using var review = new AdminLogsControl();
            review.SetCurrentRound(9);
            review.SetRoundSpinBox(9);
            review.SetLogs([hit]);
            review.CMUInspect(hit);
            review.CMUReceiveScene(new CMUSceneReply(9, hit.Id, null));
            CMUReplayRequest? sent = null;
            review.CMURequestReplay += r => sent = r;
            review.RequestReplay();
            CMUReplayReply Reply(CMUReplayRequest req) => new(9, hit.Id,
                new CMUIncidentReplay([], [], false, new CMUReplayWindow(req.Offset, -3600000, 3600000, origin, null, null, false)),
                req.Serial);
            review.CMUReceiveReplay(Reply(sent!));
            var panel = Find<CMUReplayPanel>(review)!;
            panel.Scrub(0);
            var pan = new Vector2(10f, 8f);
            Find<CMUIncidentMap>(panel)!.SetZoom(7, pan);
            panel.PlayMinutes(-1);
            panel.PlayMinutes(-1);
            Assert.That(panel.AbsoluteMillis, Is.Zero, "Extending playback never seeks.");
            Assert.That(panel.Until, Is.EqualTo(-120000));
            panel.Advance(4.75f);
            Assert.That(panel.AbsoluteMillis, Is.EqualTo(-4750));
            Assert.That(sent!.Offset, Is.EqualTo(-10000), "Prefetch the previous page.");
            review.CMUReceiveReplay(Reply(sent));
            Assert.That(Find<CMUReplayPanel>(review), Is.SameAs(panel));
            panel.Advance(1.275f);
            panel = Find<CMUReplayPanel>(review)!;
            Assert.That(panel.AbsoluteMillis, Is.EqualTo(-6000));
            Assert.That(panel.Direction, Is.EqualTo(-1));
            panel.Advance(0.016f);
            Assert.That(panel.AbsoluteMillis, Is.EqualTo(-6041), "Carry the extra frame time in reverse too.");
            panel.PlayMinutes(1);
            Assert.That(panel.Until, Is.EqualTo(53959));
            panel.Advance(0.5f);
            Assert.That(panel.AbsoluteMillis, Is.EqualTo(-5541));
            panel.SeekTime(-300000);
            var stale = sent!;
            Assert.That(stale.Offset, Is.EqualTo(-300000));
            panel.SeekTime(60000);
            Assert.That(sent!.Offset, Is.EqualTo(60000));
            review.CMUReceiveReplay(Reply(stale));
            Assert.That(Find<CMUReplayPanel>(review), Is.SameAs(panel));
            review.CMUReceiveReplay(Reply(sent!));
            panel = Find<CMUReplayPanel>(review)!;
            Assert.That(panel.AbsoluteMillis, Is.EqualTo(60000));
            Assert.That(panel.Settings.Pan, Is.EqualTo(pan));
            Assert.That(panel.Settings.Zoom, Is.EqualTo(7));
            panel.ResizeSplit(0.76f);
            Assert.That(panel.Settings.Share, Is.EqualTo(0.76f));
            panel.Expand(true);
            Assert.That(panel.Settings.Feed, Is.False);
            panel.Expand(false);
            panel.ShowHearing(true);
            Assert.That(panel.Settings.Hearing, Is.True);
            Assert.That(CMUReplayPanel.RadioDescription(new("Headset", false)), Is.EqualTo("Headset"));
            Assert.That(CMUReplayPanel.RadioDescription(new("Headset", false, "Medical", "Command")),
                Does.Contain("Medical").And.Contain("Command"));
            Assert.That(panel.Playing, Is.False);
            panel.TogglePlay();
            panel.Advance(6.025f);
            Assert.That(sent!.Offset, Is.EqualTo(70000));
            review.CMUReceiveReplay(Reply(sent));
            panel = Find<CMUReplayPanel>(review)!;
            Assert.That(panel.AbsoluteMillis, Is.EqualTo(66000));
            panel.Advance(0.016f);
            Assert.That(panel.AbsoluteMillis, Is.EqualTo(66041), "Keep the extra 25ms when crossing into the next page.");
            Assert.That(panel.Settings.Hearing, Is.True);
            Assert.That(panel.Settings.Share, Is.EqualTo(0.76f));
            Assert.That(panel.Playing, Is.True);
            panel.JumpToIncident();
            Assert.That(sent.Offset, Is.Zero);
            review.CloseClip();
            review.CMUReceiveReplay(Reply(sent));
            Assert.That(Find<CMUReplayPanel>(review), Is.Null);
        });
    }

    [Test]
    public async Task PanMovesTheViewportWithoutJumpingInTime()
    {
        await Client.WaitAssertion(() =>
        {
            var origin = new CMULogPoint(7, 120, -50, "", null);
            var log = new SharedAdminLog(1, LogType.Chat, LogImpact.Low, DateTime.UtcNow, "speech", [], [origin]);
            var window = new CMUReplayWindow(0, -60000, 60000, origin, null, null, true);
            var clip = new CMUIncidentReplay([], [], false, window);
            using var panel = new CMUReplayPanel(log, null, clip, () => { }, at: 777);
            long? moved = null;
            panel.PageRequested += (at, play, cursor, _) => moved = play && at == cursor ? at : null;
            panel.MoveCamera(new Vector2(14, 8));
            Assert.That(panel.Camera, Is.EqualTo(new CMUReplayCamera(7, 134, -58)));
            Assert.That(moved, Is.EqualTo(777));
            panel.JumpToIncident();
            Assert.That(panel.Camera, Is.Null);
        });
    }

    [Test]
    public async Task DragAndFloorChangesKeepTheSameFractionalWorldPoint()
    {
        await Client.WaitAssertion(() =>
        {
            var point = new CMULogPoint(7, 120, -50, "", null);
            var log = new SharedAdminLog(1, LogType.Chat, LogImpact.Low, DateTime.UtcNow, "speech", [], [point]);
            var window = new CMUReplayWindow(0, -60000, 60000, point, null, null, true,
                Levels: [new(7, -1), new(31, 0)]);
            var clip = new CMUIncidentReplay([], [], false, window);
            using var panel = new CMUReplayPanel(log, null, clip, () => { }, at: 777, play: false);
            var map = Find<CMUIncidentMap>(panel)!;
            var shift = new Vector2(10.25f, -8.125f);
            var middle = new Vector2(CMUIncidentReplay.MapWidth / 2f);
            map.PanTo(middle + shift);
            Assert.That(map.ViewCenter, Is.EqualTo(middle + shift));
            panel.MoveCamera(shift);
            var moved = window with { Origin = point with { X = 130, Y = -42 } };
            using var next = new CMUReplayPanel(log, null, clip with { Window = moved }, () => { },
                panel.Settings, 777, false, panel);
            var center = Find<CMUIncidentMap>(next)!.ViewCenter;
            Assert.That(center, Is.EqualTo(middle + new Vector2(0.25f, -0.125f)));
            next.SelectLevel(99);
            Assert.That(next.Camera!.Value.Map, Is.EqualTo(7));
            next.SelectLevel(31);
            Assert.That(next.Camera, Is.EqualTo(new CMUReplayCamera(31, 130, -42)));
            Assert.That(next.Settings.Pan, Is.EqualTo(center));
            Assert.That(next.AbsoluteMillis, Is.EqualTo(777));
            Assert.That(next.Playing, Is.False);
        });
    }

    [Test]
    public async Task FollowPrefetchesBeforeLeavingTheRecordedArea()
    {
        await Client.WaitAssertion(() =>
        {
            var origin = new CMULogPoint(3, 20, 10, "Sam", null);
            var log = new SharedAdminLog(1, LogType.Chat, LogImpact.Low, DateTime.UtcNow, "speech", [], [origin]);
            var window = new CMUReplayWindow(0, -60000, 60000, origin, null, null, false);
            var track = new CMUReplayTrack(14, "Sam", "CMMobHuman", "AppearanceCMUHuman",
                [new(0, 432, 432, 0, false), new(1600, 678, 432, 0, false), new(1800, 715, 432, 0, false)]);
            var clip = new CMUIncidentReplay([track], [], false, window);
            using var start = new CMUReplayPanel(log, null, clip, () => { }, at: 0);
            start.Follow(14);
            using var panel = new CMUReplayPanel(log, null, clip, () => { }, start.Settings, 0);
            long? preload = null;
            long? next = null;
            panel.PrefetchRequested += (at, listen) => preload = listen == 14 ? at : null;
            panel.PageRequested += (at, play, cursor, listen) => next = play && listen == 14 && at == cursor ? at : null;
            panel.Advance(0.1f);
            Assert.That(preload, Is.EqualTo(1800));
            Assert.That(next, Is.Null);
            panel.Advance(1.8f);
            Assert.That(next, Is.EqualTo(1800));
            Assert.That(panel.AbsoluteMillis, Is.EqualTo(1800));
        });
    }

    [Test]
    public async Task ReplayDrawsGameBubblesAndReversesHeldItemChanges()
    {
        await Client.WaitAssertion(() =>
        {
            var origin = new CMULogPoint(3, 20, 10, "Sam", null);
            var log = new SharedAdminLog(1, LogType.Chat, LogImpact.Low, DateTime.UtcNow, "speech", [], [origin]);
            var scene = new CMUIncidentScene("Dock", ["FloorSteel"], Enumerable.Repeat((byte) 1, 81).ToArray(),
                [new CMUSceneSymbol("CMMobHuman", "Sam", CMUSceneKind.Mob)], [40, 0], false, [16, 16, 0], null,
                [new CMUSceneActor(0, "AppearanceCMUHuman", false, 0, null, null, [], [], 14)]);
            using var map = new CMUIncidentMap();
            map.SetEvent(log);
            map.SetScene(scene);
            var dims = new Vector2(680, 600);
            map.Measure(dims);
            map.Arrange(UIBox2.FromDimensions(Vector2.Zero, dims));
            map.StartMotion([new CMUReplayTrack(14, "Sam", "CMMobHuman", "AppearanceCMUHuman",
                    [new(-200, 144, 144, 0, false), new(0, 144, 144, 0, false), new(200, 144, 144, 0, false)],
                    [new(-200, []), new(0, [new("left", "CMWirecutter", null, 0)]), new(200, [])],
                    Worn: [new(-200, [new("head", "CMHeadCapSPP", null, null)]), new(200, [])])],
                [new(1, 0, LogType.Chat, LogImpact.Low, "emote", [40], 14, 40, Speech: new("nods"), Chat: CMUChatKind.Emote),
                 new(2, 150, LogType.Chat, LogImpact.Low, "say", [40], 14, 40, Speech: new("Hey [admin]"), Chat: CMUChatKind.Say),
                 new(3, 190, LogType.Chat, LogImpact.Low, "radio", [40], 14, 40,
                     Speech: new("Copy", Channel: "Medical", Accent: "#48FFF4"), Chat: CMUChatKind.Radio)]);
            var preview = map.PreviewAt(40);
            var hands = Client.System<SharedHandsSystem>();
            map.Seek(0, null, 0);
            Assert.That(map.BubbleCount, Is.EqualTo(1));
            Assert.That(hands.TryGetHeldItem(preview, "left", out var tool), Is.True);
            map.Seek(200, null, 0);
            Assert.That(map.BubbleCount, Is.EqualTo(3));
            var inventory = Client.System<Content.Shared.Inventory.InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(preview, "head", out _), Is.False);
            Assert.That(CEntMan.EntityExists(tool), Is.False);
            map.Seek(-200, null, 0);
            Assert.That(map.BubbleCount, Is.Zero);
            Assert.That(inventory.TryGetSlotEntity(preview, "head", out _), Is.True);
            map.Seek(0, null, 0);
            Assert.That(hands.TryGetHeldItem(preview, "left", out _), Is.True);
            map.ShowSpeech = false;
            map.SyncBubbles();
            Assert.That(map.BubbleCount, Is.Zero);
        });
    }

    [Test]
    public async Task ReplayScrubsPausesAndKeepsTheSearchIntact()
    {
        await Client.WaitAssertion(() =>
        {
            var now = DateTime.UtcNow;
            var who = Guid.NewGuid();
            var hit = new SharedAdminLog(13, LogType.BulletHit, LogImpact.Extreme, now, "hit", [who],
                [new CMULogPoint(3, 20, 10, "Sam", who)]);
            using var review = new AdminLogsControl();
            review.SetCurrentRound(9);
            review.SetRoundSpinBox(9);
            review.SetPlayers(new() { [who] = "Sam" });
            review.SetLogs([hit]);
            review.CMUInspect(hit);
            CMUFollowFightRequest? follow = null;
            review.CMUFollow += request => follow = request;
            review.FollowLive();
            Assert.That(follow!.Participant, Is.EqualTo(who));
            Assert.That(follow.LogId, Is.EqualTo(hit.Id));
            var scene = new CMUIncidentScene("Dock", ["FloorSteel"], Enumerable.Repeat((byte) 1, 81).ToArray(),
                [new CMUSceneSymbol("CMMobHuman", "Sam", CMUSceneKind.Mob)], [40, 0], false, [16, 16, 0], null,
                [new CMUSceneActor(0, "AppearanceCMUHuman", false, 0, null, null, [], [], 14)]);
            review.CMUReceiveScene(new CMUSceneReply(9, hit.Id, scene));
            CMUReplayRequest? sent = null;
            review.CMURequestReplay += request => sent = request;
            review.RequestReplay();
            Assert.That(sent!.Id, Is.EqualTo(hit.Id));
            var clip = new CMUIncidentReplay(
                [new CMUReplayTrack(14, "Sam", "CMMobHuman", "AppearanceCMUHuman",
                    [new CMUMotionSample(-200, 112, 144, 0, false), new CMUMotionSample(200, 176, 144, 0, false)])],
                [new CMUReplayCue(12, -200, LogType.RMCGunShot, LogImpact.Low, "shot", [39]),
                 new CMUReplayCue(13, 0, LogType.BulletHit, LogImpact.Extreme, "hit", [40]),
                 new CMUReplayCue(14, 0, LogType.Damaged, LogImpact.Extreme, "injury", [40]),
                 new CMUReplayCue(15, 200, LogType.Drop, LogImpact.Low, "drop", [41])], false);
            review.CMUReceiveReplay(new CMUReplayReply(8, hit.Id, clip));
            Assert.That(Find<CMUReplayPanel>(review), Is.Null);
            review.CMUReceiveReplay(new CMUReplayReply(9, hit.Id, clip));
            var panel = Find<CMUReplayPanel>(review)!;
            foreach (var size in new[] { new Vector2(1400, 800), new Vector2(660, 480) })
            {
                review.Measure(size);
                review.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
                Assert.That(Find<CMUIncidentMap>(panel)!.Height, Is.GreaterThan(100));
                Assert.That(review.DesiredSize.X, Is.LessThanOrEqualTo(size.X));
            }
            Assert.That(panel.Playing);
            Assert.That(panel.ActiveEvent, Is.EqualTo(12));
            panel.Advance(0.28f);
            Assert.That(panel.Millis, Is.Zero);
            Assert.That(panel.ActiveEvent, Is.EqualTo(13));
            panel.Step(1);
            Assert.That(panel.Playing, Is.False);
            Assert.That(panel.ActiveEvent, Is.EqualTo(14));
            panel.Scrub(1000);
            Assert.That(panel.Millis, Is.EqualTo(200));
            panel.JumpToIncident();
            Assert.That(panel.ActiveEvent, Is.EqualTo(13));
            review.CloseClip();
            Assert.That(Find<CMUReplayPanel>(review), Is.Null);
            Assert.That(review.SelectedImpacts, Is.EquivalentTo(new[] { LogImpact.High, LogImpact.Extreme }));
            Assert.That(review.LogsContainer.Children.OfType<AdminLogLabel>().Single().Log.Id, Is.EqualTo(13));
            review.SetRoundSpinBox(8);
            follow = null;
            review.FollowLive();
            Assert.That(follow, Is.Null);
        });
    }

    [Test]
    public async Task ReviewFiltersAndTimeNavigation()
    {
        await Client.WaitAssertion(() =>
        {
            using var review = new AdminLogsControl();
            Assert.That(review.SelectedImpacts, Is.EquivalentTo(new[] { LogImpact.High, LogImpact.Extreme }));
            var actor = Guid.NewGuid();
            var target = Guid.NewGuid();
            review.SetPlayers(new() { [actor] = "Alex", [target] = "Kim" });
            var hit = new SharedAdminLog(1, LogType.BulletHit, LogImpact.Extreme, DateTime.UtcNow, "shot",
                [actor, target], [new CMULogPoint(2, 10, 5, "Alex", actor)]);
            review.SetLogs([hit]);
            review.CMUInspect(hit);
            review.Explore(hit, true);
            Assert.That(review.CMUAfter, Is.LessThan(hit.Date));
            Assert.That(review.CMUBefore, Is.EqualTo(hit.Date.AddSeconds(60)));
            Assert.That(review.SelectedPlayers, Is.EquivalentTo(hit.Players));
            Assert.That(review.SelectedImpacts, Does.Contain(LogImpact.Low));
            review.SetLogs([hit]);
            review.RestoreFilter();
            Assert.That(review.CMUAfter, Is.Null);
            Assert.That(review.SelectedImpacts, Does.Not.Contain(LogImpact.Low));
            var start = new DateTime(2026, 4, 7, 23, 58, 0, DateTimeKind.Utc);
            Assert.That(AdminLogsControl.TryTime("+00:03:10", start, start, out var time));
            Assert.That(time, Is.EqualTo(start.AddSeconds(190)));
            Assert.That(AdminLogsControl.TryTime("25:44", start, start, out _), Is.False);
            Assert.That(AdminLogsControl.TryTime("+00:33", start, null, out _), Is.False);
            Assert.That(AdminLogLabel.CMUSummary("Say from Alex (12/n32): hello | Heard by: Kim"), Is.EqualTo("Say from Alex: hello"));
            var primer = Loc.GetString("cmu-primer-party-upplinesquad");
            Assert.That(primer, Does.Contain("TWE").And.Contain("Neutral").And.Contain("Friendly"));
        });

        await Server.WaitAssertion(() =>
        {
            var logger = (AdminLogManager) Server.ResolveDependency<IAdminLogManager>();
            Assert.That(logger.CMUImpact(LogType.Damaged, LogImpact.Low, new() { ["newState"] = MobState.Alive }), Is.EqualTo(LogImpact.Low));
            Assert.That(logger.CMUImpact(LogType.Damaged, LogImpact.Low, new() { ["newState"] = MobState.Critical }), Is.EqualTo(LogImpact.Extreme));
            Assert.That(logger.CMUImpact(LogType.MeleeHit, LogImpact.Low, new()), Is.EqualTo(LogImpact.Low));
            Assert.That(logger.CMUImpact(LogType.MeleeHit, LogImpact.Medium, new() { ["damage"] = 12 }), Is.EqualTo(LogImpact.Extreme));
            Assert.That(logger.CMUImpact(LogType.ForceFeed, LogImpact.Medium, new()), Is.EqualTo(LogImpact.High));
            using var old = JsonDocument.Parse("{}");
            Assert.That(AdminLogManager.CMUReadPoints(old), Is.Null);
            var pt = new CMULogPoint(3, -1, 20, "Kim", Guid.NewGuid());
            using var json = JsonSerializer.SerializeToDocument(new { cmuPoints = new[] { pt } }, JsonSerializerOptions.Web);
            Assert.That(AdminLogManager.CMUReadPoints(json), Is.EqualTo(new[] { pt }));
        });
    }
}

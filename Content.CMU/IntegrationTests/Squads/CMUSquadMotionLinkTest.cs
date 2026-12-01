using System;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.MotionDetector;
using Content.Shared.CMU14.Visor;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Squads;

[TestFixture]
public sealed class CMUSquadMotionLinkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task NewScanIncludesOnlyNearbySquadmatesAndKeepsTheirExistingBlips()
    {
        var map = await Pair.CreateTestMap();
        var otherMap = await Pair.CreateTestMap();
        EntityUid wearer = default;
        IDetectorComponent allyTracker = default!;
        var first = new Blip(new MapCoordinates(new Vector2(1, 0), map.MapId), false);
        var second = new Blip(new MapCoordinates(new Vector2(2, 0), map.MapId), true);
        var updated = new Blip(new MapCoordinates(new Vector2(3, 0), map.MapId), false);

        await Server.WaitAssertion(() =>
        {
            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            var alpha = SEntMan.SpawnAttachedTo("SquadAlpha", map.GridCoords);
            var bravo = SEntMan.SpawnAttachedTo("SquadBravo", map.GridCoords);
            wearer = Marine(alpha, map.GridCoords);
            SEntMan.EnsureComponent<CMUSquadVisorWearerComponent>(wearer);
            allyTracker = Tracker(Marine(alpha, map.GridCoords.Offset(Vector2.UnitX * 2)), first);
            Tracker(Marine(alpha, map.GridCoords.Offset(Vector2.UnitX * 4)), second);

            // Each excluded detector has a visible marker if it ever slips into the picture.
            Tracker(wearer, updated);
            Tracker(Marine(bravo, map.GridCoords), updated);
            Tracker(Marine(alpha, map.GridCoords.Offset(Vector2.UnitX * 24)), updated);
            Tracker(Marine(alpha, otherMap.GridCoords), updated);
            Tracker(Marine(alpha, map.GridCoords), updated).LastScan = now - TimeSpan.FromMinutes(2);

            EntityUid Marine(EntityUid squad, EntityCoordinates coords)
            {
                var marine = SEntMan.SpawnAttachedTo("CMMobHuman", coords);
                Server.System<SquadSystem>().AssignSquad(marine, squad, null);
                return marine;
            }

            IDetectorComponent Tracker(EntityUid carrier, Blip blip)
            {
                var coords = SEntMan.GetComponent<TransformComponent>(carrier).Coordinates;
                var tracker = SEntMan.SpawnAttachedTo("RMCMotionDetector", coords);
                Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(carrier, tracker), Is.True);
                IDetectorComponent detector = SEntMan.GetComponent<MotionDetectorComponent>(tracker);
                detector.ScanDuration = TimeSpan.FromMinutes(1);
                detector.LastScan = now;
                detector.Blips = [blip];
                return detector;
            }
        });

        await Pair.RunTicksSync(30);
        Blip[] firstPicture = [];
        await Server.WaitAssertion(() =>
        {
            firstPicture = SEntMan.GetComponent<CMUSquadMotionLinkComponent>(wearer).Blips.ToArray();
            Assert.That(firstPicture, Is.EquivalentTo(new[] { first, second }));
            allyTracker.Blips = [updated];
        });
        await Pair.RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<CMUSquadMotionLinkComponent>(wearer).Blips, Is.EqualTo(firstPicture));
            allyTracker.LastScan = Server.ResolveDependency<IGameTiming>().CurTime;
        });
        await Pair.RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            var expected = firstPicture.Select(blip => blip == first ? updated : blip);
            Assert.That(SEntMan.GetComponent<CMUSquadMotionLinkComponent>(wearer).Blips, Is.EqualTo(expected));
        });
    }
}

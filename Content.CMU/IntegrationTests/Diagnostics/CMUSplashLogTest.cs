using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Administration.Logs;
using Content.Server.Fluids.EntitySystems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Database;
using Content.Shared.FixedPoint;

namespace Content.IntegrationTests.CMU14.Diagnostics;

[TestFixture]
public sealed class CMUSplashLogTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, AdminLogsEnabled = true };
    [SidedDependency(Side.Server)] private readonly IAdminLogManager _logs = null!;

    [Test]
    public async Task OnlyTargetsReceivingLiquidGenerateSplashLogs()
    {
        var map = await Pair.CreateTestMap();
        var marker = Guid.NewGuid().ToString();
        await Server.WaitAssertion(() =>
        {
            var source = SEntMan.SpawnAtPosition(null, map.GridCoords.Offset(new Vector2(5, 0)));
            Server.System<MetaDataSystem>().SetEntityName(source, marker);
            var target = SEntMan.SpawnAtPosition("RMCCigarette", map.GridCoords);
            Assert.That(SEntMan.HasComponent<ReactiveComponent>(target), Is.True);
            var puddles = Server.System<PuddleSystem>();
            puddles.TrySplashSpillAt(source, map.GridCoords, new Solution("Water", FixedPoint2.FromCents(3)),
                out _, sound: false, user: source);
            puddles.TrySplashSpillAt(source, map.GridCoords, new Solution("Water", 10),
                out _, sound: false, user: source);
        });

        // Both calls are synchronous. The positive transfer marks the end of this ordered log batch.
        await PoolManager.WaitUntil(Server, async () =>
        {
            var logs = await _logs.CurrentRoundLogs(new LogFilter { Types = [LogType.Landed] });
            var splashes = logs.Where(log => log.Message.Contains(marker)).ToList();
            if (splashes.Count == 0)
                return false;

            Assert.That(splashes, Has.Count.EqualTo(1));
            return true;
        });
    }
}

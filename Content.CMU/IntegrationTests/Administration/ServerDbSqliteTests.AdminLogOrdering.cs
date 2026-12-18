using System.Text.Json;
using Content.Server.Administration.Logs;
using Content.Server.Database;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;

namespace Content.IntegrationTests.Tests.Preferences;

public sealed partial class ServerDbSqliteTests
{
    [Test]
    public async Task AdminLogDateTiesAndNexusCursorUseTheirOwnOrder()
    {
        var db = GetDb(Server);
        var (server, _) = await db.AddOrGetServer("CMU log ordering");
        var round = await db.AddNewRound(server);
        var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        AdminLog Entry(int id, int seconds) => new()
        {
            RoundId = round,
            Id = id,
            Date = start.AddSeconds(seconds),
            Type = LogType.Action,
            Impact = LogImpact.Low,
            Message = $"Event {id}",
            Json = JsonDocument.Parse("{}"),
            Players = [],
        };

        // Events 1 and 3 have the same timestamp. Insertion order differs from event time.
        await db.AddAdminLogs([Entry(1, 2), Entry(2, 0), Entry(3, 2), Entry(4, 1)]);

        async Task<List<int>> Read(LogFilter filter)
        {
            var ids = new List<int>();
            await foreach (var log in db.GetAdminLogs(filter))
                ids.Add(log.Id);
            return ids;
        }

        var byDate = new LogFilter { Round = round, DateOrder = DateOrder.Ascending };
        Assert.That(await Read(byDate), Is.EqualTo(new[] { 2, 4, 1, 3 }));
        byDate.DateOrder = DateOrder.Descending;
        Assert.That(await Read(byDate), Is.EqualTo(new[] { 3, 1, 4, 2 }));

        foreach (var order in new[] { DateOrder.Ascending, DateOrder.Descending })
        {
            var page = new LogFilter { Round = round, OrderByLogId = true, DateOrder = order, Limit = 2 };
            var first = await Read(page);
            Assert.That(first, Has.Count.EqualTo(2));
            page.LastLogId = first[^1];
            var second = await Read(page);
            Assert.That(second, Has.Count.EqualTo(2));
            first.AddRange(second);
            Assert.That(first, Is.EqualTo(order == DateOrder.Ascending ? new[] { 1, 2, 3, 4 } : new[] { 4, 3, 2, 1 }));
            page.LastLogId = second[^1];
            Assert.That(await Read(page), Is.Empty);
        }
    }
}

using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using Content.Server._RuMC14.Nexus;
using Content.Server.Administration;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Microsoft.Extensions.Primitives;
using Robust.Shared.Network;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusForumTest
{
    private static readonly string Token = new('a', 32);
    private static readonly string Key = new('k', 32);
    private static readonly NexusForumAccess Access = NexusForumAccess.Create(Token, "123", Key)!;

    [Test]
    public void ReadOnlyFeedRequiresBothCredentialsAndExactForum()
    {
        const string path = "/nexus/v1/forum/events";
        foreach (var key in new[] { null, Token, Key[1..], new string('a', 201), Key + ",", Key + "\n", Key + " " })
            Assert.That(NexusForumAccess.Create(Token, "123", key), Is.Null);
        foreach (var id in new[] { null, "0123", "123 ", "-123", "0" })
            Assert.That(NexusForumAccess.Create(Token, id, Key), Is.Null);
        Assert.That(NexusForumAccess.Create(null, "123", Key), Is.Null);

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + Token));
        var headers = new Dictionary<string, StringValues>
        {
            ["Authorization"] = "Bearer " + Token,
            ["X-Nexus-Forum-Id"] = "123",
            ["X-Nexus-Forum-Key"] = Key,
        };
        HttpStatusCode Check(string route = path, HttpMethod? method = null, bool enabled = true)
            => ServerApi.AuthorizeNexusRequest(route, method ?? HttpMethod.Get, headers, digest,
                enabled ? Access : null, out _, out _);

        Assert.That(Check(), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(Check(enabled: false), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(Check(method: HttpMethod.Post), Is.EqualTo(HttpStatusCode.MethodNotAllowed));
        Assert.That(Check(path + "/"), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(Check("/nexus/v1/tickets/action", HttpMethod.Post), Is.EqualTo(HttpStatusCode.BadRequest));
        headers["X-Nexus-Forum-Id"] = "124";
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Forbidden));
        headers["X-Nexus-Forum-Id"] = new StringValues(new[] { "123", "123" });
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Forbidden));
        headers["X-Nexus-Forum-Id"] = "123";
        headers["X-Nexus-Forum-Key"] = new StringValues(new[] { Key, Key });
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Forbidden));
        headers["X-Nexus-Forum-Key"] = Token;
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Forbidden));
        headers.Remove("X-Nexus-Forum-Key");
        headers["X-Nexus-Discord-User"] = "456";
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(Check("/nexus/v1/session"), Is.EqualTo(HttpStatusCode.OK));
        headers["X-Nexus-Forum-Key"] = Key;
        headers["Authorization"] = "Bearer " + Key;
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Unauthorized));
        headers.Remove("Authorization");
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Current = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Current;
    }

    private static NexusForumEvent Event(Guid instance, int round, string text)
        => new(Guid.NewGuid().ToString("N"), instance, round, 1, Guid.NewGuid(), "Colonist", DateTimeOffset.UtcNow,
            "player", "Colonist", text, "Open", null, true, false, "A");

    [Test]
    public async Task OutboxResumesInOrderWithoutReadingOldArchivesOrOtherForums()
    {
        var dir = Directory.CreateTempSubdirectory("NexusForum-");
        try
        {
            var clock = new Clock();
            var warnings = new List<string>();
            NexusForumFeed Open(NexusForumAccess? access = null)
                => new(dir.FullName, access ?? Access, TimeSpan.FromDays(1), warnings.Add, clock);

            File.WriteAllText(Path.Combine(dir.FullName, "12.jsonl"), "historical archive");
            var instance = Guid.NewGuid();
            var data = Enumerable.Range(0, 27).Select(i => Event(instance, i, i.ToString())).ToArray();
            using (var feed = Open())
            {
                Assert.That((await feed.ReadAsync(null, default)).Events, Is.Empty);
                foreach (var item in data)
                    feed.Queue(item);
                feed.Queue(data[^1]);
            }

            var restart = Event(Guid.NewGuid(), 0, "restart");
            using (var feed = Open())
                feed.Queue(restart);
            using (var feed = Open())
            {
                var first = await feed.ReadAsync(null, default);
                Assert.That(first.Events, Is.EqualTo(data.Take(25)));
                Assert.That(first.More, Is.True);
                Assert.That(first.Gap, Is.False);
                var second = await feed.ReadAsync(first.Events[^1].Cursor, default);
                Assert.That(second.Events, Is.EqualTo(data.Skip(25).Append(restart)));
                Assert.That(second.More, Is.False);
                Assert.That(second.Gap, Is.False);
                Assert.That((await feed.ReadAsync(restart.Cursor, default)).Events, Is.Empty);
            }
            using (var other = Open(NexusForumAccess.Create(Token, "456", Key)))
            {
                var page = await other.ReadAsync(data[0].Cursor, default);
                Assert.That(page.Events, Is.Empty);
                Assert.That(page.Gap, Is.True);
            }
            clock.Current = clock.Current.AddDays(2);
            var recent = Event(Guid.NewGuid(), 1, "new");
            using (var feed = Open())
                feed.Queue(recent);
            using (var feed = Open())
            {
                var page = await feed.ReadAsync(data[0].Cursor, default);
                Assert.That(page.Events, Is.EqualTo(new[] { recent }));
                Assert.That(page.Gap, Is.True);
            }
            Assert.That(warnings, Is.Empty);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Test]
    public async Task RecoverableDiskFailureKeepsOrderAndReportsOverflow()
    {
        var dir = Directory.CreateTempSubdirectory("NexusForum-");
        try
        {
            var blocker = Path.Combine(dir.FullName, "ForumFeed");
            File.WriteAllText(blocker, "");
            var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var feed = new NexusForumFeed(dir.FullName, Access, TimeSpan.FromDays(1),
                _ => failed.TrySetResult(), capacity: 1);
            var data = Enumerable.Range(1, 4).Select(i => Event(Guid.NewGuid(), i, i.ToString())).ToArray();
            feed.Queue(data[0]);
            await failed.Task.WaitAsync(timeout.Token);
            feed.Queue(data[1]);
            feed.Queue(data[2]);
            File.Delete(blocker);
            while ((await feed.ReadAsync(null, timeout.Token)).Events.Count < 2)
                await Task.Delay(50, timeout.Token);
            feed.Queue(data[3]);
            NexusForumPage page;
            do
            {
                await Task.Delay(50, timeout.Token);
                page = await feed.ReadAsync(null, timeout.Token);
            } while (page.Events.Count < 3);
            Assert.That(page.Events, Is.EqualTo(new[] { data[0], data[1], data[3] }));
            Assert.That(page.Gap, Is.True);
            Assert.That((await feed.ReadAsync(data[3].Cursor, timeout.Token)).Gap, Is.False);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Test]
    public async Task OnlyTicketsPreservedFromLobbyMoveOnceToTheFirstRound()
    {
        await using var pair = await PoolManager.GetServerClient();
        var dir = Directory.CreateTempSubdirectory("NexusForum-");
        try
        {
            var player = new NetUserId(Guid.NewGuid());
            var other = new NetUserId(Guid.NewGuid());
            var warnings = new List<string>();
            NexusForumFeed Open() => new(dir.FullName, Access, TimeSpan.FromDays(1), warnings.Add);
            using (var feed = Open())
            {
                await pair.Server.WaitAssertion(() =>
                {
                    var api = pair.Server.ResolveDependency<ServerApi>();
                    var journal = pair.Server.System<NexusTicketJournal>();
                    var tickets = pair.Server.System<CMUTicketSystem>();
                    tickets.Reset();
                    var previous = api.ForumFeed;
                    api.ForumFeed = feed;
                    try
                    {
                        var lobby = tickets.RecordMessage(player, player, "Colonist", "Ask", false, true,
                            DateTime.UtcNow, "Ask")!;
                        var regular = tickets.RecordMessage(other, other, "Other", "Ask", false, true,
                            DateTime.UtcNow, "Ask")!;
                        // Pool servers can already be in a round. Seed the two captured states without
                        // mutating GameTicker or issuing a global round change on a shared test server.
                        tickets.NexusActivity(lobby).InForumLobby = true;
                        tickets.NexusActivity(regular).InForumLobby = false;
                        journal.MoveForumLobbyTickets(0);
                        journal.MoveForumLobbyTickets(41);
                        journal.MoveForumLobbyTickets(42);
                        tickets.Reset();
                        var reused = tickets.RecordMessage(player, player, "Colonist", "New", false, true,
                            lobby.OpenedAt.AddMinutes(1), "New")!;
                        Assert.That(reused.Id, Is.EqualTo(lobby.Id));
                        tickets.NexusActivity(reused).InForumLobby = false;
                        journal.MoveForumLobbyTickets(43);
                    }
                    finally
                    {
                        api.ForumFeed = previous;
                        tickets.Reset();
                    }
                });
            }
            using var reader = Open();
            var page = await reader.ReadAsync(null, default);
            var move = page.Events.Single(e => e.PreviousRound != null);
            Assert.That(move.PreviousRound, Is.Zero);
            Assert.That(move.Kind, Is.EqualTo("status"));
            Assert.That(move.Round, Is.EqualTo(41));
            Assert.That(move.Player, Is.EqualTo(player.UserId));
            Assert.That(move.Ticket, Is.EqualTo(page.Events[0].Ticket));
            Assert.That(move.Version, Is.EqualTo(page.Events[1].Version));
            Assert.That(warnings, Is.Empty);
        }
        finally
        {
            dir.Delete(true);
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NativeLifecycleProducesPlainTextAndDoesNotExposeStaffCommentsToPlayers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var dir = Directory.CreateTempSubdirectory("NexusForum-");
        try
        {
            var warnings = new List<string>();
            NexusForumFeed Open() => new(dir.FullName, Access, TimeSpan.FromDays(1), warnings.Add);
            var player = new NetUserId(Guid.NewGuid());
            var admin = new NetUserId(Guid.NewGuid());
            var assignee = new NetUserId(Guid.NewGuid());
            var instance = Guid.Empty;
            var round = -1;
            var version = "";
            using (var feed = Open())
            {
                await pair.Server.WaitAssertion(() =>
                {
                    var api = pair.Server.ResolveDependency<ServerApi>();
                    var tickets = pair.Server.System<CMUTicketSystem>();
                    tickets.Reset();
                    instance = api.NexusInstance;
                    round = pair.Server.System<GameTicker>().RoundId;
                    var previous = api.ForumFeed;
                    api.ForumFeed = feed;
                    try
                    {
                        var formatted = $"[color=red]{admin.UserId}[/color]";
                        tickets.RecordMessage(player, player, "Colonist", formatted, false, true, DateTime.UtcNow,
                            "Literal [brackets] <help>");
                        tickets.TryAcknowledge(player, admin, "Duty");
                        tickets.RecordMessage(player, admin, "Duty", formatted, true, false, DateTime.UtcNow, "Private");
                        tickets.NexusAssign(player, admin, "Duty", assignee, "Responder");
                        tickets.RecordMessage(player, assignee, "Responder", formatted, false, true, DateTime.UtcNow, "Reply");
                        tickets.TryClose(player, assignee, "Responder", "Resolved");
                        tickets.NexusReopen(player, admin, "Duty", "Investigate");
                        tickets.RecordSystemLine(player, new SharedBwoinkSystem.BwoinkTextMessage(player,
                            SharedBwoinkSystem.SystemUserId, "[color=red]Left[/color]", DateTime.UtcNow, false));
                        version = tickets.NexusActivity(tickets.GetTicket(player)!).Version;
                        var self = JsonSerializer.Serialize(api.NexusPersonalTicket(player, 0));
                        Assert.That(self, Does.Not.Contain("Private").And.Not.Contain("Duty").And.Not.Contain("Responder"));
                        // A direct first reply claims without acknowledgement. Releasing it must not
                        // offer the canned acknowledgement again, even though the ticket is Open.
                        tickets.TryClose(player, admin, "Duty", "Done");
                        tickets.RecordMessage(player, player, "Colonist", formatted, false, true, DateTime.UtcNow, "Next");
                        tickets.RecordMessage(player, admin, "Duty", formatted, false, true, DateTime.UtcNow, "Direct");
                        tickets.TryUnclaim(player, admin, "Duty");
                    }
                    finally
                    {
                        api.ForumFeed = previous;
                        tickets.Reset();
                    }
                });
            }
            using var reader = Open();
            var page = await reader.ReadAsync(null, default);
            var events = page.Events;
            Assert.That(events.Select(e => e.Kind), Is.EqualTo(new[]
            {
                "status", "player", "acknowledge", "comment", "status", "staff", "status", "status", "system",
                "status", "status", "player", "staff", "status",
            }));
            Assert.That(events.All(e => e.Instance == instance && e.Round == round && e.Player == player.UserId &&
                e.Timestamp.Offset == TimeSpan.Zero && !string.IsNullOrEmpty(e.Version)), Is.True);
            Assert.That(events[1].Text, Is.EqualTo("Literal [brackets] <help>"));
            Assert.That(events[1].Waiting, Is.True);
            Assert.That(events[2].Acknowledged, Is.True);
            Assert.That(events[2].Answered, Is.False);
            Assert.That(events[2].Waiting, Is.True);
            Assert.That(events[3].Text, Is.EqualTo("Private"));
            Assert.That(events[4].AuthorName, Is.EqualTo("Duty"));
            Assert.That(events[4].ClaimedBy, Is.EqualTo("Responder"));
            Assert.That(events[5].Waiting, Is.False);
            Assert.That(events[5].Answered, Is.True);
            Assert.That(events[5].Text, Is.EqualTo("Reply"));
            Assert.That(events[6].Status, Is.EqualTo("Closed"));
            Assert.That(events[6].Text, Is.EqualTo("Resolved"));
            Assert.That(events[7].Status, Is.EqualTo("Open"));
            Assert.That(events[7].Text, Is.EqualTo("Investigate"));
            Assert.That(events[8].Text, Is.EqualTo("Left"));
            Assert.That(events[8].Version, Is.EqualTo(version));
            Assert.That(events[^3].Answered, Is.False);
            Assert.That(events[^2].Status, Is.EqualTo("Claimed"));
            Assert.That(events[^1].Status, Is.EqualTo("Open"));
            Assert.That(events[^1].ClaimedBy, Is.Null);
            Assert.That(events[^1].Acknowledged, Is.False);
            Assert.That(events[^1].Answered, Is.True);
            var json = JsonSerializer.SerializeToElement(page, JsonSerializerOptions.Web);
            Assert.That(json.GetProperty("events")[events.Count - 1].GetProperty("answered").GetBoolean(), Is.True);
            var first = json.GetProperty("events")[0];
            foreach (var field in new[] { "text", "authorName", "claimedBy" })
                Assert.That(first.GetProperty(field).ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(json.GetRawText(), Does.Not.Contain(admin.UserId.ToString()).And.Not.Contain("[color"));
            Assert.That(warnings, Is.Empty);
        }
        finally
        {
            dir.Delete(true);
        }
        await pair.CleanReturnAsync();
    }
}

using System.Text.Json;
using Content.DiscordBot;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class ForumDeliveryTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-12-17T14:00:00Z");
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // Emulates Discord accepting a request before the client loses its response.
    // CMU14 class
    private sealed class Forum : INexusForumTransport
    {
        internal readonly List<string> Titles = [];
        internal readonly List<NexusForumPost> Headers = [];
        internal readonly List<(ulong Thread, string Marker)> Threads = [];
        internal readonly List<(ulong Thread, string Marker)> Posts = [];
        internal readonly List<bool> Creates = [];
        internal readonly List<(string Marker, bool Recover)> Sends = [];
        internal readonly List<string> Updates = [];
        internal bool LoseCreate;
        internal bool BadResult;
        internal int LoseSend;
        internal Exception? UpdateFailure;
        internal TaskCompletionSource? Hold;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<(ulong Thread, ulong Header)> CreateAsync(string title, NexusForumPost header,
            string marker, bool recover, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            Assert.That(header.Card.Footer?.Text, Does.EndWith(marker));
            Assert.That(marker, Does.Match("^NX-[0-9A-F]{16}$"));
            Creates.Add(recover);
            if (BadResult)
            {
                BadResult = false;
                return Task.FromResult((0UL, 0UL));
            }

            var thread = recover ? Threads.LastOrDefault(t => t.Marker == marker).Thread : 0UL;
            if (thread == 0)
            {
                thread = 100UL + (ulong) Threads.Count;
                Threads.Add((thread, marker));
                Titles.Add(title);
                Headers.Add(header);
            }
            if (LoseCreate)
            {
                LoseCreate = false;
                throw new TimeoutException();
            }
            return Task.FromResult((thread, thread + 500UL));
        }

        public async Task SendAsync(ulong thread, NexusForumPost message, string marker, bool recover, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            Assert.That(message.Card.Footer?.Text, Does.EndWith(marker));
            Sends.Add((marker, recover));
            Started.TrySetResult();
            if (Hold != null)
                await Hold.Task.WaitAsync(cancel);
            if (recover && Posts.Contains((thread, marker)))
                return;
            Posts.Add((thread, marker));
            if (Posts.Count == LoseSend)
                throw new TimeoutException();
        }

        public Task UpdateHeaderAsync(NexusForumBinding binding, NexusForumPost header, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            Assert.That(Threads.Any(pair => pair.Thread == binding.Thread), Is.True);
            var marker = header.Card.Footer?.Text.Split(" · ")[^1] ?? "";
            Assert.That(marker, Does.Match("^NX-[0-9A-F]{16}$"));
            Updates.Add(marker);
            if (UpdateFailure is { } failure)
            {
                UpdateFailure = null;
                throw failure;
            }
            Headers.Add(header);
            return Task.CompletedTask;
        }
    }

    private DirectoryInfo _root = default!;
    private Forum _forum = default!;
    private Clock _clock = default!;

    [SetUp]
    public void Start()
    {
        _root = Directory.CreateTempSubdirectory("NexusForumTest-");
        _forum = new Forum();
        _clock = new Clock();
    }

    [TearDown]
    public void Clean() => _root.Delete(true);

    private NexusForumDelivery Delivery(ulong guild = 11, ulong forum = 22, int days = 30) =>
        new(_root.FullName, guild, forum, _forum, days, _clock);
    private static string Cursor() => Guid.NewGuid().ToString("N");
    private NexusForumEvent Event() => new(Cursor(), Guid.NewGuid(), 0, 7, Guid.NewGuid(), "PrivatePlayer",
        _clock.Now, "player", "PrivateAuthor", "PrivateBody", "Open", "PrivateStaff", true, false, "PrivateVersion");

    [Test]
    public async Task GameOpeningStatusCreatesOnlyTheStarterBeforeTheFirstQuestion()
    {
        var player = Event() with { ClaimedBy = null };
        var start = player with { Cursor = Cursor(), Kind = "status", Waiting = false, AuthorName = null, Text = null };
        await Delivery().DeliverAsync(start, default);
        Assert.That(_forum.Threads.Count, Is.EqualTo(1));
        Assert.That(_forum.Posts, Is.Empty);
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(start.Cursor));
        await Delivery().DeliverAsync(player, default);
        Assert.That(_forum.Threads.Count, Is.EqualTo(1));
        Assert.That(_forum.Posts.Count, Is.EqualTo(1));
        Assert.That(_forum.Updates.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task OneThreadPerTicketAcrossRestartsWithoutPersistingConversation()
    {
        var line = Event();
        Assert.That(await Delivery().CursorAsync(default), Is.Null);
        await Delivery().DeliverAsync(line, default);
        await Delivery().DeliverAsync(line, default);
        var second = line with { Cursor = Cursor(), Kind = "comment", Status = "Claimed" };
        await Delivery().DeliverAsync(second, default);
        Assert.That(_forum.Threads.Count, Is.EqualTo(1));
        Assert.That(_forum.Posts.Count, Is.EqualTo(2));
        Assert.That(_forum.Posts[0].Marker, Is.Not.EqualTo(_forum.Posts[1].Marker));
        Assert.That(_forum.Updates, Is.EqualTo(new[] { _forum.Threads.Single().Marker }));
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(second.Cursor));
        Assert.That(await Delivery().FindAsync(100, default),
            Is.EqualTo(new NexusForumBinding(100, 600, line.Instance, 0, 7, line.Player)));
        Assert.That(await Delivery().FindAsync(999, default), Is.Null);

        foreach (var other in new[]
                 {
                     line with { Cursor = Cursor(), Instance = Guid.NewGuid() },
                     line with { Cursor = Cursor(), Round = 1 },
                     line with { Cursor = Cursor(), Ticket = 8 },
                     line with { Cursor = Cursor(), Player = Guid.NewGuid() },
                 })
            await Delivery().DeliverAsync(other, default);

        Assert.That(_forum.Threads.Select(pair => pair.Marker).Distinct().Count(), Is.EqualTo(5));
        foreach (var file in _root.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            Assert.That(file.Name, Does.Not.Contain("Private").And.Not.EndWith(".tmp"));
            Assert.That(await File.ReadAllTextAsync(file.FullName), Does.Not.Contain("Private"));
        }
    }

    // CMU14 Nexus Begin: titles belong to creation, status and round belong to the live card.
    [Test]
    public async Task ChangesOfOwnerAndWaitingStateOnlyEditTheStarter()
    {
        var first = Event() with { Round = 22, ClaimedBy = null };
        await Delivery().DeliverAsync(first, default);
        var assigned = first with { Kind = "status", ClaimedBy = "Fox", Status = "Claimed" };
        var released = first with { Kind = "status", AuthorName = "Fox" };
        var answered = assigned with { Kind = "staff", Waiting = false, Answered = true, ClaimedBy = "Delta" };
        foreach (var e in new[] { assigned, released, answered, answered with { Status = "Closed", Kind = "status" } })
            await Delivery().DeliverAsync(e with { Cursor = Cursor() }, default);

        Assert.That(_forum.Titles, Is.EqualTo(new[] { $"Ахелп №{first.Ticket} · Раунд 22 · {first.PlayerName}" }));
        Assert.That(_forum.Headers, Has.Count.EqualTo(5));
        Assert.That(_forum.Headers[1].Card.Description, Does.Contain("Fox"));
        Assert.That(_forum.Headers[2].Card.Description, Does.Contain("Никто не взял"));
        Assert.That(_forum.Headers[3].Card.Description, Does.Contain("Delta").And.Not.Contain("Ждёт ответа"));
        Assert.That(_forum.Headers[4].Card.Description, Does.Contain("Закрыто"));
        Assert.That(_forum.Posts, Has.Count.EqualTo(5));
    }

    [Test]
    public async Task LobbyThreadMovesOnceAcrossRestartAndFailedHeaderUpdate()
    {
        var lobby = Event();
        await Delivery().DeliverAsync(lobby, default);
        var move = lobby with { Cursor = Cursor(), Kind = "status", PreviousRound = 0, Round = 47 };
        _forum.UpdateFailure = new HttpRequestException();
        Assert.ThrowsAsync<HttpRequestException>(() => Delivery().DeliverAsync(move, default));
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(lobby.Cursor));
        Assert.That(await Delivery().FindAsync(100, default),
            Is.EqualTo(new NexusForumBinding(100, 600, lobby.Instance, 47, lobby.Ticket, lobby.Player)));
        await Delivery().DeliverAsync(move, default);
        await Delivery().DeliverAsync(move, default);
        var reply = move with { Cursor = Cursor(), Kind = "staff", PreviousRound = null };
        await Delivery().DeliverAsync(reply, default);
        Assert.That(_forum.Threads.Count, Is.EqualTo(1));
        Assert.That(_forum.Posts.Select(post => post.Thread), Is.EqualTo(new ulong[] { 100, 100, 100 }));
        Assert.That(_forum.Updates.Distinct().Count(), Is.EqualTo(1));
        Assert.That(_forum.Titles.Single(), Does.Contain("Лобби"));
        Assert.That(_forum.Headers.Last().Card.Author?.Name, Does.Contain("47"));
        Assert.That(_root.EnumerateFiles("ticket-*.json", SearchOption.AllDirectories).Count(), Is.EqualTo(1));
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(reply.Cursor));
    }
    // CMU14 End

    [Test]
    public async Task InterruptedLobbyIndexMoveRecoversBeforeExpiryAndNeverCreatesAnotherThread()
    {
        var lobby = Event();
        await Delivery(days: 1).DeliverAsync(lobby, default);
        var move = lobby with { Cursor = Cursor(), Kind = "status", PreviousRound = 0, Round = 47 };

        // Derive the target filename in a separate synthetic store. Interrupt the forward write after the
        // reverse index was changed, just as a process stopping between the two atomic replaces would do.
        var probe = new Forum();
        var separate = new NexusForumDelivery(Path.Combine(_root.FullName, "probe"), 11, 22, probe, clock: _clock);
        await separate.DeliverAsync(move, default);
        var marker = probe.Threads.Single().Marker;
        var path = Path.Combine(_root.FullName, "11", "22", $"ticket-{marker}.json.tmp");
        using (new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAsync<IOException>(() => Delivery(days: 1).DeliverAsync(move, default));
        }
        Assert.That(_forum.Posts.Count, Is.EqualTo(1));
        _clock.Now = _clock.Now.AddDays(2);
        var resumed = Delivery(days: 1);
        Assert.That(await resumed.CursorAsync(default), Is.EqualTo(lobby.Cursor));
        Assert.That((await resumed.FindAsync(100, default))?.Round, Is.EqualTo(47));
        await resumed.DeliverAsync(move, default);
        Assert.That(_forum.Threads.Count, Is.EqualTo(1));
        Assert.That(_forum.Posts.Select(post => post.Thread), Is.EqualTo(new ulong[] { 100, 100 }));
        Assert.That(await resumed.CursorAsync(default), Is.EqualTo(move.Cursor));
    }

    [Test]
    public async Task LobbyTransferNeedsAnExplicitStatusForTheSameInstancePlayerAndTicket()
    {
        var lobby = Event();
        await Delivery().DeliverAsync(lobby, default);
        var move = lobby with { Kind = "status", PreviousRound = 0, Round = 47 };
        foreach (var other in new[]
                 {
                     move with { Cursor = Cursor(), Instance = Guid.NewGuid() },
                     move with { Cursor = Cursor(), Player = Guid.NewGuid() },
                     move with { Cursor = Cursor(), Ticket = lobby.Ticket + 1 },
                     move with { Cursor = Cursor(), Round = 48, PreviousRound = null },
                     move with { Cursor = Cursor(), Round = 49, PreviousRound = 1 },
                     move with { Cursor = Cursor(), Round = 50, Kind = "player" },
                 })
            await Delivery().DeliverAsync(other, default);

        Assert.That(_forum.Threads.Count, Is.EqualTo(7));
        Assert.That((await Delivery().FindAsync(100, default))?.Round, Is.Zero);
        await Delivery().DeliverAsync(move with { Cursor = Cursor() }, default);
        Assert.That(_forum.Threads.Count, Is.EqualTo(7));
        Assert.That((await Delivery().FindAsync(100, default))?.Round, Is.EqualTo(47));
    }

    [Test]
    public async Task UnknownThreadCreationUsesMarkerAndBlocksLaterEvents()
    {
        var line = Event();
        _forum.LoseCreate = true;
        Assert.ThrowsAsync<TimeoutException>(() => Delivery().DeliverAsync(line, default));
        Assert.That(await Delivery().CursorAsync(default), Is.Null);
        Assert.ThrowsAsync<InvalidOperationException>(() => Delivery().DeliverAsync(Event(), default));
        await Delivery().DeliverAsync(line, default);
        Assert.That(_forum.Creates, Is.EqualTo(new[] { false, true }));
        Assert.That(_forum.Threads.Count, Is.EqualTo(1));
        Assert.That(_forum.Posts.Count, Is.EqualTo(1));
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(line.Cursor));
    }

    [Test]
    public async Task SplitPostRecoversOnlyTheUnconfirmedPartAndSurvivesRetention()
    {
        var line = Event() with { Text = new string('я', 9400) };
        _forum.LoseSend = 2;
        Assert.ThrowsAsync<TimeoutException>(() => Delivery(days: 1).DeliverAsync(line, default));
        _clock.Now = _clock.Now.AddDays(2);
        Assert.That(await Delivery(days: 1).CursorAsync(default), Is.Null);
        Assert.That(await Delivery(days: 1).FindAsync(100, default), Is.Not.Null);
        await Delivery(days: 1).DeliverAsync(line, default);
        Assert.That(_forum.Threads.Count, Is.EqualTo(1));
        Assert.That(_forum.Sends.Select(call => call.Recover), Is.EqualTo(new[] { false, false, true, false }));
        Assert.That(_forum.Sends[1].Marker, Is.EqualTo(_forum.Sends[2].Marker));
        Assert.That(_forum.Posts.Count, Is.EqualTo(3));
        Assert.That(_forum.Posts.Select(post => post.Marker[^1]), Is.EqualTo(new[] { '0', '1', '2' }));
        Assert.That(await Delivery(days: 1).FindAsync(100, default), Is.Not.Null);
        _clock.Now = _clock.Now.AddDays(2);
        Assert.That(await Delivery(days: 1).CursorAsync(default), Is.EqualTo(line.Cursor));
        Assert.That(await Delivery(days: 1).FindAsync(100, default), Is.Null);
        Assert.That(_root.EnumerateFiles("*.json", SearchOption.AllDirectories).Single().Name, Is.EqualTo("progress.json"));
    }

    [Test]
    public async Task FailedHeaderEditResumesAfterAllConfirmedPosts() // CMU14: only edit the starter.
    {
        var first = Event();
        var next = first with { Cursor = Cursor(), Kind = "status", Status = "Closed" };
        await Delivery().DeliverAsync(first, default);
        _forum.UpdateFailure = new HttpRequestException();
        Assert.ThrowsAsync<HttpRequestException>(() => Delivery().DeliverAsync(next, default));
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(first.Cursor));
        Assert.That(await Delivery().FindAsync(100, default), Is.Not.Null);
        await Delivery().DeliverAsync(next, default);
        Assert.That(_forum.Threads.Count, Is.EqualTo(1));
        Assert.That(_forum.Sends.Count, Is.EqualTo(2));
        Assert.That(_forum.Updates.Count, Is.EqualTo(2));
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(next.Cursor));
    }

    [Test]
    public async Task ConfirmedMissingRootInvalidatesOldButtonsAndReplacesOnlyTheCurrentEvent()
    {
        var first = Event();
        var next = first with { Cursor = Cursor(), Kind = "staff" };
        await Delivery().DeliverAsync(first, default);
        _forum.UpdateFailure = new NexusForumThreadGoneException();
        Assert.ThrowsAsync<NexusForumThreadGoneException>(() => Delivery().DeliverAsync(next, default));
        Assert.That(await Delivery().FindAsync(100, default), Is.Null);
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(first.Cursor));
        await Delivery().DeliverAsync(next, default);
        Assert.That(_forum.Creates, Is.EqualTo(new[] { false, false }));
        Assert.That(_forum.Posts.Count(item => item.Thread == 101), Is.EqualTo(1));
        Assert.That(_forum.Posts[2].Marker, Is.EqualTo(_forum.Posts[1].Marker));
        Assert.That(await Delivery().FindAsync(100, default), Is.Null);
        Assert.That((await Delivery().FindAsync(101, default))?.Player, Is.EqualTo(first.Player));
    }

    [Test]
    public async Task DestinationSwitchCannotReuseCursorBindingOrMarker()
    {
        var line = Event();
        await Delivery().DeliverAsync(line, default);
        foreach (var other in new[] { Delivery(12, 22), Delivery(11, 23) })
        {
            Assert.That(await other.CursorAsync(default), Is.Null);
            Assert.That(await other.FindAsync(100, default), Is.Null);
            await other.DeliverAsync(line, default);
        }
        Assert.That(_forum.Threads.Select(pair => pair.Marker).Distinct().Count(), Is.EqualTo(3));
        Assert.That(await Delivery().FindAsync(101, default), Is.Null);
        var origin = Path.Combine(_root.FullName, "11", "22");
        var target = Path.Combine(_root.FullName, "12", "22");
        File.Copy(Path.Combine(origin, "progress.json"), Path.Combine(target, "progress.json"), true);
        File.Copy(Path.Combine(origin, "thread-100.json"), Path.Combine(target, "thread-100.json"), true);
        Assert.ThrowsAsync<JsonException>(() => Delivery(12, 22).CursorAsync(default));
        Assert.ThrowsAsync<JsonException>(() => Delivery(12, 22).FindAsync(100, default));
    }

    [Test]
    public async Task CorruptForwardLinkCannotPostInAnotherTicketInTheSameForum()
    {
        var first = Event();
        var other = Event();
        await Delivery().DeliverAsync(first, default);
        await Delivery().DeliverAsync(other, default);
        var path = Path.Combine(_root.FullName, "11", "22", $"ticket-{_forum.Threads.First().Marker}.json");
        var entry = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        entry["Binding"]!["Thread"] = 101;
        entry["Binding"]!["Header"] = 601;
        await File.WriteAllTextAsync(path, entry.ToJsonString());

        Assert.That(await Delivery().FindAsync(100, default), Is.Null);
        Assert.That((await Delivery().FindAsync(101, default))?.Player, Is.EqualTo(other.Player));
        Assert.ThrowsAsync<JsonException>(() => Delivery().DeliverAsync(first with { Cursor = Cursor() }, default));
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(other.Cursor));
        Assert.That(_forum.Posts.Count, Is.EqualTo(2));
    }

    [Test]
    public async Task LookupsAreIndependentOfNetworkAndConcurrentDeliveryIsSerialized()
    {
        var delivery = Delivery();
        var line = Event();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _forum.Hold = hold;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var send = delivery.DeliverAsync(line, timeout.Token);
        await _forum.Started.Task.WaitAsync(timeout.Token);
        var second = delivery.DeliverAsync(line, timeout.Token);
        try
        {
            Assert.That(await delivery.FindAsync(100, timeout.Token), Is.Not.Null);
            Assert.That(await delivery.CursorAsync(timeout.Token), Is.Null);
        }
        finally
        {
            hold.TrySetResult();
            await Task.WhenAll(send, second);
        }
        Assert.That(_forum.Posts.Count, Is.EqualTo(1));
        Assert.That(await delivery.CursorAsync(default), Is.EqualTo(line.Cursor));
    }

    [Test]
    public async Task MalformedConfirmationOrBrokenCheckpointCannotSkipOrRepostMessages()
    {
        _forum.BadResult = true;
        var line = Event();
        Assert.ThrowsAsync<InvalidOperationException>(() => Delivery().DeliverAsync(line, default));
        Assert.That(await Delivery().CursorAsync(default), Is.Null);
        await Delivery().DeliverAsync(line, default);
        Assert.That(_forum.Creates, Is.EqualTo(new[] { false, true }));
        var path = _root.EnumerateFiles("progress.json", SearchOption.AllDirectories).Single().FullName;
        await File.WriteAllTextAsync(path, """{"Guild":11,"Forum":22}""");
        Assert.ThrowsAsync<JsonException>(() => Delivery().DeliverAsync(line, default));
        File.Delete(path);
        Assert.ThrowsAsync<JsonException>(() => Delivery().CursorAsync(default));
        Assert.That(_forum.Posts.Count, Is.EqualTo(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Delivery(days: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Delivery(days: 366));
    }

    [Test]
    public async Task OnlyAConfirmedGapAllowsContinuingBeyondAnExpiredOperation()
    {
        _forum.LoseCreate = true;
        var old = Event();
        Assert.ThrowsAsync<TimeoutException>(() => Delivery().DeliverAsync(old, default));
        var next = Event();
        Assert.ThrowsAsync<InvalidOperationException>(() => Delivery().DeliverAsync(next, default));
        await Delivery().DeliverAsync(next, default, gap: true);
        Assert.That(await Delivery().CursorAsync(default), Is.EqualTo(next.Cursor));
        Assert.That(_forum.Posts.Count, Is.EqualTo(1));
        Assert.That(_forum.Creates, Is.EqualTo(new[] { false, false }));
    }
}

using System.Net;
using System.Text.Json;
using Content.DiscordBot;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class SubscriptionsTests
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _time = DateTimeOffset.Parse("2026-12-17T10:00:00Z");
        public override DateTimeOffset GetUtcNow() => _time;
        public void Advance(int seconds) => _time = _time.AddSeconds(seconds);
    }

    private sealed class Fake
    {
        internal readonly Clock Clock = new();
        internal Guid Server = Guid.NewGuid();
        internal int Round = 10;
        internal object[] Tickets = [];
        internal readonly Dictionary<ulong, string> Keys = new() { [1] = "one-private", [2] = "two-private" };
        internal readonly List<(ulong Actor, string Text)> Messages = [];
        internal readonly List<string> Calls = [];
        internal bool CanDm = true;
        internal bool Ready;
        internal bool Reply;
        internal int Penalties;
        internal HttpStatusCode PenaltyStatus = HttpStatusCode.OK;
        internal HttpStatusCode FeedStatus = HttpStatusCode.OK;

        internal object Ticket(int id, ulong? owner = null, bool waiting = true) => new
        {
            id, owner = owner == null ? null : Keys[owner.Value], claimed = owner != null,
            waiting, lastPlayerAt = Clock.GetUtcNow(), preview = "confidential",
        };

        internal Task<(HttpStatusCode, string)> Get(ulong actor, string route)
        {
            Calls.Add(route);
            object payload;
            switch (route)
            {
                case "session":
                    payload = new { instance = Server, dutyKey = Keys.GetValueOrDefault(actor),
                        access = new { tickets = Keys.ContainsKey(actor) } };
                    break;
                case "tickets/duty":
                case "tickets/duty?page=1":
                    if (FeedStatus != HttpStatusCode.OK)
                        return Task.FromResult((FeedStatus, ""));
                    payload = new { instance = Server, round = Round, total = Tickets.Length,
                        tickets = Tickets.Skip(route.Contains('?') ? 100 : 0).Take(100) };
                    break;
                case "tickets/self":
                    payload = new { ticket = Reply ? new { id = 1, text = "private" } : null };
                    break;
                case "penalties/self":
                    if (PenaltyStatus != HttpStatusCode.OK)
                        return Task.FromResult((PenaltyStatus, ""));
                    payload = new { total = Penalties, penalties = Array.Empty<object>() };
                    break;
                case "profile/progress?role=Pilot":
                    payload = new { requirements = new[] { new { met = Ready } } };
                    break;
                default:
                    throw new AssertionException($"Unexpected request to {route}.");
            }

            return Task.FromResult((HttpStatusCode.OK, JsonSerializer.Serialize(payload)));
        }

        internal Task<bool> Send(ulong actor, string text, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (CanDm)
                Messages.Add((actor, text));
            return Task.FromResult(CanDm);
        }

        internal NexusSubscriptions App(string? file = null) => new(Clock, Get, Send, file);
    }

    [Test]
    public async Task DisabledAndExpiredShiftsDoNotPoll()
    {
        var fake = new Fake();
        var app = fake.App();
        await app.PollDutyAsync();
        Assert.That(fake.Calls, Is.Empty);
        await app.ConfigureDutyAsync(1, true);
        await app.ConfigureDutyAsync(1, true);
        Assert.That(fake.Messages.Count, Is.EqualTo(1));
        var state = await app.PreferencesAsync(1);
        Assert.That(state.Available, Is.False);
        Assert.That(state.DutyUntil, Is.EqualTo(fake.Clock.GetUtcNow().AddHours(2)));
        fake.Clock.Advance(7200);
        fake.Calls.Clear();
        await app.PollDutyAsync();
        Assert.That(fake.Calls, Is.Empty);
        Assert.That((await app.PreferencesAsync(1)).DutyUntil, Is.Null);
    }

    [Test]
    public async Task ShiftRequiresPermissionAndWorkingPrivateMessages()
    {
        var fake = new Fake();
        var app = fake.App();
        await app.ConfigureDutyAsync(3, true);
        Assert.That((await app.PreferencesAsync(3)).DutyUntil, Is.Null);
        Assert.That(fake.Messages, Is.Empty);
        fake.CanDm = false;
        await app.ConfigureDutyAsync(1, true);
        var state = await app.PreferencesAsync(1);
        Assert.That(state.DutyUntil, Is.Null);
        Assert.That(state.DutyNotice, Is.Not.Null);
    }

    [Test]
    public async Task SharedFeedSendsOnlyCountsAndRechecksEachRecipient()
    {
        var fake = new Fake();
        fake.Tickets = [fake.Ticket(8)];
        var app = fake.App();
        await app.ConfigureDutyAsync(1, true);
        await app.ConfigureDutyAsync(2, true);
        fake.Calls.Clear();
        fake.Messages.Clear();
        await app.PollDutyAsync();
        Assert.That(fake.Messages, Is.Empty);
        Assert.That(fake.Calls, Is.EqualTo(new[] { "tickets/duty" }));

        fake.Calls.Clear();
        fake.Tickets = [fake.Ticket(8), fake.Ticket(9), fake.Ticket(10)];
        await app.PollDutyAsync();
        Assert.That(fake.Calls, Is.EqualTo(new[] { "tickets/duty", "session", "session" }));
        Assert.That(fake.Messages.Count, Is.EqualTo(2));
        foreach (var (_, text) in fake.Messages)
        {
            Assert.That(text, Does.Contain("№10").And.Contain("**2**").And.Contain("/nexus panel"));
            Assert.That(text, Does.Not.Contain("confidential").And.Not.Contain("private"));
        }

        fake.Clock.Advance(61);
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Count, Is.EqualTo(2));
    }

    // CMU14 Begin: preserve active lobby requests without masking reused numbers.
    [Test]
    public async Task LobbyCarryOverDoesNotAlertButReplacementDoes()
    {
        var fake = new Fake { Round = 0 };
        var app = fake.App();
        await app.ConfigureDutyAsync(1, true);
        fake.Messages.Clear();
        var opened = fake.Clock.GetUtcNow();
        fake.Tickets = [new { id = 1, openedAt = opened, waiting = true, lastPlayerAt = opened }];
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Single().Text, Does.Contain("Лобби").And.Not.Contain("№0"));
        fake.Round = 51;
        fake.Clock.Advance(61);
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Count, Is.EqualTo(1));
        fake.Tickets = [new { id = 1, openedAt = fake.Clock.GetUtcNow(), waiting = true, lastPlayerAt = fake.Clock.GetUtcNow() }];
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Last().Text, Does.Contain("№51").And.Contain("общей очереди"));
    }

    [Test]
    public async Task AssignmentDoesNotHideNewQuestionInSameSummary()
    {
        var fake = new Fake { Round = 0 };
        fake.Tickets = [fake.Ticket(1)];
        var app = fake.App();
        await app.ConfigureDutyAsync(1, true);
        fake.Messages.Clear();
        fake.Round = 53;
        fake.Clock.Advance(20);
        fake.Tickets = [fake.Ticket(1, 1)];
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Single().Text, Does.Contain("Назначено тебе").And.Contain("Повторные сообщения"));
        fake.Clock.Advance(80);
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Count, Is.EqualTo(1));
    }
    // CMU14 End

    [Test]
    public async Task AssignmentAndPlayerRepliesFollowCurrentOwnerAndCoalesce()
    {
        var fake = new Fake();
        fake.Tickets = [fake.Ticket(1, 1)];
        var app = fake.App();
        await app.ConfigureDutyAsync(1, true);
        await app.ConfigureDutyAsync(2, true);
        fake.Messages.Clear();
        fake.Tickets = [fake.Ticket(1, 2)];
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Single().Actor, Is.EqualTo(2));
        Assert.That(fake.Messages.Single().Text, Does.Contain("Назначено"));
        for (var n = 0; n < 2; n++)
        {
            fake.Clock.Advance(20);
            fake.Tickets = [fake.Ticket(1, 2)];
            await app.PollDutyAsync();
        }

        Assert.That(fake.Messages.Count, Is.EqualTo(1));
        fake.Clock.Advance(20);
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Count, Is.EqualTo(2));
        Assert.That(fake.Messages.Last().Actor, Is.EqualTo(2));
        Assert.That(fake.Messages.Last().Text, Does.Contain("Повторные"));
        fake.Clock.Advance(61);
        fake.Tickets = [fake.Ticket(1, 2, waiting: false)];
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Count, Is.EqualTo(2));
    }

    [TestCase("relink")]
    [TestCase("revoke")]
    [TestCase("restart")]
    [TestCase("denied")]
    [TestCase("dm")]
    public async Task InvalidRecipientStopsSilently(string reason)
    {
        var fake = new Fake();
        var app = fake.App();
        await app.ConfigureDutyAsync(1, true);
        fake.Messages.Clear();
        switch (reason)
        {
            case "relink": fake.Keys[1] = "other"; break;
            case "revoke": fake.Keys.Remove(1); break;
            case "restart": fake.Server = Guid.NewGuid(); break;
            case "denied": fake.FeedStatus = HttpStatusCode.Forbidden; break;
            case "dm": fake.CanDm = false; break;
        }
        fake.Tickets = [fake.Ticket(7)];
        await app.PollDutyAsync();
        Assert.That(fake.Messages, Is.Empty);
        var state = await app.PreferencesAsync(1);
        Assert.That(state.DutyUntil, Is.Null);
        Assert.That(state.DutyNotice != null, Is.EqualTo(reason == "dm"));
    }

    [Test]
    public async Task QueueBeyondOnePageAndTemporaryFailure()
    {
        var fake = new Fake();
        fake.Tickets = Enumerable.Range(1, 100).Select(n => fake.Ticket(n)).ToArray();
        var app = fake.App();
        await app.ConfigureDutyAsync(1, true);
        fake.Messages.Clear();
        fake.Tickets = [..fake.Tickets, fake.Ticket(101)];
        fake.FeedStatus = HttpStatusCode.TooManyRequests;
        await app.PollDutyAsync();
        Assert.That((await app.PreferencesAsync(1)).DutyNotice, Is.Not.Null);
        fake.FeedStatus = HttpStatusCode.OK;
        await app.PollDutyAsync();
        Assert.That(fake.Messages.Single().Text, Does.Contain("**1**"));
        Assert.That((await app.PreferencesAsync(1)).DutyNotice, Is.Null);
    }

    [Test]
    public async Task StopWhileCheckingPermissionsPreventsDelivery()
    {
        var fake = new Fake();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delay = false;
        var app = new NexusSubscriptions(fake.Clock, async (actor, route) =>
        {
            if (delay && route == "session")
            {
                waiting.SetResult();
                await gate.Task;
            }
            return await fake.Get(actor, route);
        }, fake.Send);

        await app.ConfigureDutyAsync(1, true);
        fake.Messages.Clear();
        fake.Tickets = [fake.Ticket(7)];
        delay = true;
        var poll = app.PollDutyAsync();
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await app.ConfigureDutyAsync(1, false);
        gate.SetResult();
        await poll;
        Assert.That(fake.Messages, Is.Empty);
    }

    [Test]
    public async Task SlowDmDoesNotBlockPanelsAndOptOutCancelsIt()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{}");
            var fake = new Fake();
            var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var app = new NexusSubscriptions(fake.Clock, fake.Get, async (actor, text, token) =>
            {
                if (!fake.Ready)
                    return true;
                waiting.SetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), token);
                return true;
            }, file);

            await app.TrackRoleAsync(1, "Pilot");
            fake.Ready = true;
            var send = app.NotifyIfChanged(1);
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await app.PreferencesAsync(2).WaitAsync(TimeSpan.FromSeconds(3));
            await app.TrackRoleAsync(1, null).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.CatchAsync<OperationCanceledException>(async () => await send);
            Assert.That((await app.PreferencesAsync(1)).Role, Is.Null);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task RoleOptInIsIndependentAndPersistentWithoutDuty()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{}");
            var fake = new Fake();
            var app = fake.App(file);
            await app.TrackRoleAsync(1, "Pilot");
            Assert.That(fake.Calls, Is.EqualTo(new[] { "profile/progress?role=Pilot" }));
            await app.ConfigureDutyAsync(1, true);
            var reloaded = fake.App(file);
            Assert.That(await reloaded.PreferencesAsync(1), Is.EqualTo(new NexusPreferences(true, false, "Pilot")));
            fake.Messages.Clear();
            fake.Ready = true;
            await reloaded.NotifyIfChanged(1);
            await reloaded.NotifyIfChanged(1);
            Assert.That(fake.Messages.Single().Text, Does.Contain("Требования по времени"));
            await reloaded.TrackRoleAsync(1, null);
            Assert.That((await reloaded.PreferencesAsync(1)).Role, Is.Null);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task TemporaryPenaltyFailureDoesNotDelayTicketOrLosePenalty()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{}");
            var fake = new Fake { PenaltyStatus = HttpStatusCode.ServiceUnavailable };
            var app = fake.App(file);
            await app.ConfigureAsync(1, true);
            Assert.That((await app.PreferencesAsync(1)).Enabled, Is.False);
            fake.PenaltyStatus = HttpStatusCode.OK;
            await app.ConfigureAsync(1, true);
            fake.Messages.Clear();
            fake.Reply = true;
            fake.Penalties++;
            fake.PenaltyStatus = HttpStatusCode.Forbidden;
            await app.NotifyIfChanged(1);
            Assert.That(fake.Messages, Is.Empty);
            fake.PenaltyStatus = HttpStatusCode.ServiceUnavailable;
            await app.NotifyIfChanged(1);
            await app.NotifyIfChanged(1);
            Assert.That(fake.Messages.Single().Text, Does.Contain("Мой ахелп").And.Not.Contain("private"));
            fake.PenaltyStatus = HttpStatusCode.OK;
            await app.NotifyIfChanged(1);
            await app.NotifyIfChanged(1);
            Assert.That(fake.Messages.Count, Is.EqualTo(2));
            Assert.That(fake.Messages.Last().Text, Does.Contain("Наказания").And.Not.Contain("Мой ахелп"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task PersonalOptInKeepsPendingRoleReminder()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{}");
            var fake = new Fake();
            var app = fake.App(file);
            await app.TrackRoleAsync(1, "Pilot");
            fake.Messages.Clear();
            fake.Ready = true;
            await app.ConfigureAsync(1, true);
            await app.NotifyIfChanged(1);
            await app.NotifyIfChanged(1);
            Assert.That(fake.Messages.Single().Text, Does.Contain("Требования по времени"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task LegacySettingsPreservedAndPersonalOptOutDoesNotAffectDuty()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{"1":{"Role":"Pilot","Baseline":{"Ticket":"","Penalties":"","TimeReady":false},"RetryAfter":"2020-01-01T00:00:00Z"}}""");
            var fake = new Fake();
            var app = fake.App(file);
            Assert.That(await app.PreferencesAsync(1), Is.EqualTo(new NexusPreferences(true, true, "Pilot")));
            await app.TrackRoleAsync(1, null);
            Assert.That(await app.PreferencesAsync(1), Is.EqualTo(new NexusPreferences(true, true)));
            await app.ConfigureDutyAsync(1, true);
            await app.ConfigureAsync(1, false);
            var state = await app.PreferencesAsync(1);
            Assert.That(state.Enabled, Is.False);
            Assert.That(state.DutyUntil, Is.Not.Null);
        }
        finally
        {
            File.Delete(file);
        }
    }
}

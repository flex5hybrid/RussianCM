using System.Net;
using System.Text.Json;
using Content.DiscordBot;
using Content.DiscordBot.Modules;
using Discord;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class LiveTests
{
    private sealed class Fake : IDisposable
    {
        private readonly string _path = Path.GetTempFileName();
        internal string Account = "account-A";
        internal string Phase = "round";
        internal int Round = 1;
        internal string Map = "Harbor";
        internal bool Open;
        internal bool Direct = true;
        internal bool Linked = true;
        internal readonly List<string> Sent = [];
        internal readonly List<string> Requests = [];

        internal Fake() => File.WriteAllText(_path, "{}");
        public void Dispose() => File.Delete(_path);

        internal NexusSubscriptions App() => new(TimeProvider.System, Get, (_, text, token) =>
        {
            token.ThrowIfCancellationRequested();
            if (Direct)
                Sent.Add(text);
            return Task.FromResult(Direct);
        }, _path);

        private Task<(HttpStatusCode, string)> Get(ulong actor, string path)
        {
            Requests.Add(path);
            if (!Linked)
                return Task.FromResult((HttpStatusCode.Forbidden, ""));
            object payload = path switch
            {
                "server/live?job=" or "server/live?job=Pilot" => new
                {
                    watchKey = Account, phase = Phase, round = Round, map = Map, mapName = "Порт @everyone",
                    jobs = path.EndsWith("Pilot") ? new[] { new { id = "Pilot", name = "Пилот <@345>", open = Open } } : [],
                },
                "session" => new { watchKey = Account },
                "tickets/self" => new { },
                "penalties/self" => new { total = 0, penalties = Array.Empty<object>() },
                "profile/progress?role=Medic" => new { requirements = new[] { new { met = false } } },
                _ => throw new AssertionException($"Unexpected route {path}."),
            };
            return Task.FromResult((HttpStatusCode.OK, JsonSerializer.Serialize(payload)));
        }
    }

    [Test]
    public async Task StartMapAndSlotCoalesceAndSurviveRestartAndSlotFlapping()
    {
        using var fake = new Fake { Phase = "lobby" };
        var app = fake.App();
        await app.WatchAsync(1, "watch-round-on", null, null, fake.Account);
        await app.WatchAsync(1, "watch-map", "Harbor", "Порт", fake.Account);
        await app.WatchAsync(1, "watch-job", "Pilot", "Пилот", fake.Account);
        Assert.That(fake.Sent, Has.Count.EqualTo(1));
        fake.Sent.Clear();
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent, Is.Empty);

        fake.Open = true;
        fake.Phase = "round";
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent.Single(), Does.Contain("№1").And.Contain("Порт").And.Contain("Пилот"));
        Assert.That(fake.Sent.Single(), Does.Not.Contain(fake.Account).And.Not.Contain("@everyone").And.Not.Contain("<@"));
        Assert.That(fake.Requests.All(route => route.StartsWith("server/live?job=")), Is.True);

        var fresh = fake.App();
        var settings = await fresh.PreferencesAsync(1, fake.Account);
        Assert.That(settings.Enabled, Is.False);
        Assert.That(settings.Watch, Is.EqualTo(new NexusWatch(true, "Harbor", "Порт", "Pilot", "Пилот")));
        await fresh.NotifyIfChanged(1);
        fake.Open = false;
        await fresh.NotifyIfChanged(1);
        fake.Open = true;
        await fresh.NotifyIfChanged(1);
        Assert.That(fake.Sent, Has.Count.EqualTo(1));
        fake.Round++;
        await fresh.NotifyIfChanged(1);
        Assert.That(fake.Sent.Last(), Does.Contain("№2").And.Contain("Пилот"));
        Assert.That(fake.Sent, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ExistingSlotIsReportedInlineAndOnlyNextRoundCanNotifyAgain()
    {
        using var fake = new Fake { Open = true };
        var app = fake.App();
        var status = await app.WatchAsync(1, "watch-job", "Pilot", "Пилот", fake.Account);
        Assert.That(status, Does.Contain("Место уже есть"));
        fake.Sent.Clear();
        fake.Open = false;
        await app.NotifyIfChanged(1);
        fake.Open = true;
        await app.NotifyIfChanged(1);
        fake.Open = false;
        fake.Round++;
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent, Is.Empty);
        fake.Open = true;
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent.Single(), Does.Contain("Пилот"));
    }

    [Test]
    public async Task MapOnlyFiltersAndTurningOffNeverChangesOtherOptIns()
    {
        using var fake = new Fake();
        var app = fake.App();
        await app.WatchAsync(1, "watch-map", "Harbor", "Порт", fake.Account);
        await app.ConfigureAsync(1, true, "Medic", fake.Account);
        await app.ConfigureAsync(1, false, "Medic", fake.Account);
        fake.Sent.Clear();
        fake.Round++;
        fake.Map = "Castle";
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent, Is.Empty);
        fake.Round++;
        fake.Map = "Harbor";
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent.Single(), Does.Contain("Порт"));
        await app.WatchAsync(1, "watch-map-off", null, null, fake.Account);
        var state = await app.PreferencesAsync(1, fake.Account);
        Assert.That(state.Enabled, Is.False);
        Assert.That(state.Watch, Is.Null);
        Assert.That(state.Role, Is.EqualTo("Medic"));
        await app.TrackRoleAsync(1, null, fake.Account);
        fake.Requests.Clear();
        await app.NotifyIfChanged(1);
        Assert.That(fake.Requests, Is.Empty);
    }

    [Test]
    public async Task RelinkAndUnlinkNeverDeliverOldPreferences()
    {
        using var fake = new Fake();
        var app = fake.App();
        await app.WatchAsync(1, "watch-round-on", null, null, fake.Account);
        fake.Sent.Clear();
        fake.Round++;
        fake.Linked = false;
        await app.NotifyIfChanged(1);
        Assert.That((await app.PreferencesAsync(1, fake.Account)).Watch, Is.Null);
        fake.Account = "account-B";
        fake.Linked = true;
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent, Is.Empty);
        Assert.That((await app.PreferencesAsync(1, fake.Account)).Watch, Is.Null);
        await app.WatchAsync(1, "watch-round-on", null, null, fake.Account);
        fake.Account = "account-C";
        fake.Sent.Clear();
        fake.Round++;
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent, Is.Empty);
        Assert.That((await app.PreferencesAsync(1, fake.Account)).Watch, Is.Null);
        Assert.That((await fake.App().PreferencesAsync(1, fake.Account)).Watch, Is.Null);
    }

    [Test]
    public async Task ClosedDirectMessagesAndMissingStorageDoNotOptIn()
    {
        using var fake = new Fake { Direct = false };
        var app = fake.App();
        var status = await app.WatchAsync(1, "watch-round-on", null, null, fake.Account);
        Assert.That(status, Does.Contain("Открой личные сообщения"));
        Assert.That((await app.PreferencesAsync(1)).Watch, Is.Null);
        var disabled = NexusLive.Render(NexusLive.Server(NexusView.Home),
            JsonSerializer.SerializeToElement(new { phase = "lobby", jobs = Array.Empty<object>() }), new());
        Assert.That(disabled.Options.Values.Any(step => step.Preference), Is.False);
    }

    [Test]
    public void ServerCardAndBoundedMenusPreserveNavigationAndKeepKeysPrivate()
    {
        var server = NexusLive.Server(NexusView.Home with { ActorKey = "private" });
        var prefs = new NexusPreferences(true, Watch: new(true, "Moon", "Луна", "Pilot", "Пилот"));
        var payload = JsonSerializer.SerializeToElement(new
        {
            watchKey = "secret", phase = "round", round = 21, mode = "Восстание", mapName = "Порт @everyone",
            online = 20, capacity = 100, joining = true, seconds = 3670, total = 31,
            jobs = Enumerable.Range(1, 25).Select(i => new { id = $"Job{i}", name = $"Должность {i}", open = true,
                slots = i == 1 ? (int?) null : i }),
        });
        var panel = NexusLive.Render(server, payload, prefs);
        Assert.That(panel.Card.Title, Does.Contain("Порт").And.Not.Contain("@everyone"));
        Assert.That(panel.Card.Description, Does.Contain("№21").And.Contain("20 из 100").And.Contain("1 ч 1 мин"));
        Assert.That(panel.Card.Fields.First().Value, Does.Contain("∞").And.Not.Contain("secret"));
        Assert.That(panel.Controls.Components.Count, Is.LessThanOrEqualTo(5));
        var jobs = panel.Options.Values.Single(s => s.View.Route == "server/jobs").View;
        Assert.That(jobs.ActorKey, Is.EqualTo("private"));
        var catalog = NexusLive.Render(jobs with { Slice = 4 }, payload, prefs);
        var selection = catalog.Options.Values.Last(s => s.Action == "watch-job");
        Assert.That(selection.Role, Is.EqualTo("Job25"));
        Assert.That(selection.View, Is.EqualTo(server));
        Assert.That(selection.Preference, Is.True);
        Assert.That(catalog.Options.Values.Any(s => s.View.Page == 1 && s.View.Slice == 0), Is.True);
        var map = panel.Options.Values.Single(s => s.View.Route == "server/maps").View;
        var maps = NexusLive.Render(map, JsonSerializer.SerializeToElement(new
        {
            total = 1, maps = new[] { new { id = "Harbor", name = "Порт" } },
        }), prefs);
        var menu = maps.Controls.Components.SelectMany(row => row.Components).OfType<SelectMenuComponent>().Single();
        Assert.That(menu.Options.Single().Label, Is.EqualTo("Порт"));
        Assert.That(maps.Options.Values.Single(s => s.Action == "watch-map").Role, Is.EqualTo("Harbor"));
    }

    [Test]
    public async Task StartingMapWatchPreservesPendingSlotAlert()
    {
        using var fake = new Fake { Open = false };
        var app = fake.App();
        await app.WatchAsync(1, "watch-job", "Pilot", "Пилот", fake.Account);
        Assert.That(fake.Sent, Has.Count.EqualTo(1));
        fake.Sent.Clear();

        fake.Open = true;
        await app.WatchAsync(1, "watch-map", "Harbor", "Порт", fake.Account);
        await app.NotifyIfChanged(1);
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent, Has.Count.EqualTo(1));
        Assert.That(fake.Sent.Single(), Does.Contain("Пилот"));
    }

    [Test]
    public async Task EnablingRoundAlertsPreservesPendingMapAlert()
    {
        using var fake = new Fake { Phase = "lobby" };
        var app = fake.App();
        await app.WatchAsync(1, "watch-map", "Harbor", "Порт", fake.Account);
        Assert.That(fake.Sent, Has.Count.EqualTo(1));
        fake.Sent.Clear();

        fake.Phase = "round";
        await app.WatchAsync(1, "watch-round-on", null, null, fake.Account);
        await app.NotifyIfChanged(1);
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent, Has.Count.EqualTo(1));
        Assert.That(fake.Sent.Single(), Does.Contain("Порт"));
    }

    [Test]
    public async Task AddingJobWatchPreservesPendingRoundStart()
    {
        using var fake = new Fake { Phase = "lobby" };
        var app = fake.App();
        await app.WatchAsync(1, "watch-round-on", null, null, fake.Account);
        fake.Sent.Clear();

        fake.Phase = "round";
        fake.Open = true;
        await app.WatchAsync(1, "watch-job", "Pilot", "Пилот", fake.Account);
        await app.NotifyIfChanged(1);
        await app.NotifyIfChanged(1);
        Assert.That(fake.Sent, Has.Count.EqualTo(1));
        Assert.That(fake.Sent.Single(), Does.Contain("Начался раунд").And.Not.Contain("Пилот"));
    }
}

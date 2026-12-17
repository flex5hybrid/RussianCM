using System.Net;
using System.Text.Json;
using Content.DiscordBot;
using Content.DiscordBot.Modules;
using Discord;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class WorkflowTests
{
    private static readonly Guid Server = Guid.NewGuid();
    private static readonly Guid Player = Guid.NewGuid();
    private static readonly NexusAccess Staff = new(true, true, true, true, true, true);
    private static readonly DateTimeOffset Time = new(2026, 12, 17, 18, 30, 0, TimeSpan.FromHours(3));

    private static JsonElement Json(object data) => JsonSerializer.SerializeToElement(data);
    private static Task<(HttpStatusCode, string)> Ok(object data) =>
        Task.FromResult((HttpStatusCode.OK, JsonSerializer.Serialize(data)));
    private static object Session(string key = "a", Guid? instance = null) =>
        new { instance = instance ?? Server, actorKey = key, access = Staff };
    private static NexusStep Button(NexusPanel panel, string label)
    {
        var control = panel.Controls.Components.SelectMany(row => row.Components).OfType<ButtonComponent>()
            .Single(button => button.Label == label);
        return panel.Options[control.CustomId.Split(':')[2]];
    }

    private static JsonElement Ticket(string version = "old", string status = "Open", bool online = true) => Json(new
    {
        instance = Server, round = 9, total = 1,
        ticket = new { id = 12, player = Player, playerName = "Pilot", online, status, version,
            openedAt = Time, waiting = true, canAcknowledge = status == "Open", canAssign = true },
        history = new[] { new { kind = "player", authorName = "Pilot", body = version } },
    });

    private static NexusPanel Render(NexusView view, JsonElement data) => NexusWorkspace.Render(view, data, Staff, "");
    private static NexusPanel TicketPanel(bool online = true) =>
        Render(new("tickets/history", "Обращение", ActorKey: "a"), Ticket(online: online));

    [TestCase("Взять", "claim")]
    [TestCase("Взять и подтвердить", "acknowledge")]
    public void TakingAndAcknowledgingAreSeparate(string label, string action)
    {
        var step = Button(TicketPanel(), label);
        var mutation = NexusWorkflow.Mutation(step);
        var body = Json(mutation.Body);
        Assert.That(mutation.Path, Is.EqualTo("tickets/action"));
        Assert.That(body.GetProperty("Action").GetString(), Is.EqualTo(action));
        Assert.That(body.GetProperty("ExpectedVersion").GetString(), Is.EqualTo("old"));
        Assert.That(body.GetProperty("ExpectedActor").GetString(), Is.EqualTo("a"));
        Assert.That(body.GetProperty("Player").GetGuid(), Is.EqualTo(Player));
        Assert.That(body.GetProperty("Round").GetInt32(), Is.EqualTo(9));
    }

    [TestCase("reply", "Open", true)]
    [TestCase("comment", "Open", true)]
    [TestCase("reply", "Closed", false)]
    public async Task ChangedConversationNeverResends(string action, string state, bool canEdit)
    {
        var draft = TicketPanel().Options.Values.Single(s => s.Action == action) with { Text = "Черновик", Confirm = true };
        var posts = 0;
        var app = new NexusWorkflow((actor, path, body) =>
        {
            if (body != null)
            {
                posts++;
                Assert.That(path, Is.EqualTo("tickets/action"));
                Assert.That(Json(body).GetProperty("ExpectedVersion").GetString(), Is.EqualTo("old"));
                return Task.FromResult((HttpStatusCode.Conflict, """{"Message":"ticket state changed"}"""));
            }
            if (path == "session")
                return Ok(Session());
            Assert.That(path, Is.EqualTo($"tickets/history?ticket=12&player={Player:D}"));
            return Ok(Ticket("new", state));
        });
        var result = await app.Run(5, draft, "");
        Assert.That(posts, Is.EqualTo(1));
        Assert.That(result.Status, Does.Contain("не отправлен"));
        Assert.That(result.Panel.Options.Values.Any(o => o.Text == "Черновик"), Is.EqualTo(canEdit));
        Assert.That(result.Panel.Controls.Components.Count, Is.LessThanOrEqualTo(5));
        if (canEdit)
        {
            var retry = Button(result.Panel, "Мой черновик");
            Assert.That(retry.Action, Is.EqualTo(action));
            Assert.That(retry.View.Version, Is.EqualTo("new"));
            Assert.That(retry.UsesForm && !retry.Writes, Is.True);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task RelinkOrRestartStopsOldConfirmedForm(bool restart)
    {
        var calls = 0;
        var app = new NexusWorkflow((actor, path, body) =>
        {
            calls++;
            Assert.That(path, Is.EqualTo("session"));
            Assert.That(body, Is.Null);
            return Ok(restart ? Session(instance: Guid.NewGuid()) : Session("changed"));
        });
        var result = await app.Run(5, Button(TicketPanel(), "Ответить игроку") with { Text = "OK", Confirm = true }, "");
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(result.Panel.Card.Description, Does.Contain(restart ? "перезапущен" : "Привязка"));
        Assert.That(result.Panel.Options.Values.All(s => !s.Writes), Is.True);
    }

    [Test]
    public void OfflineDraftExplainsWhereMessageWillGo()
    {
        var draft = NexusForms.Read(Button(TicketPanel(false), "Ответить игроку"), "Сообщение");
        var result = NexusForms.Preview(draft);
        Assert.That(result.Card.Description, Does.Contain("вне игры").And.Contain("до конца раунда"));
        Assert.That(Button(result, "Исправить").Text, Is.EqualTo("Сообщение"));
        Assert.That(Button(result, "Отмена").Writes, Is.False);
    }

    [TestCase("365 дней", 525600)]
    [TestCase("2 ч", 120)]
    [TestCase("30мин", 30)]
    [TestCase("2д", 2880)]
    [TestCase("БЕССРОЧНО", 0)]
    public void DurationRoundTripsInModal(string input, int minutes)
    {
        var view = new NexusView("staff/penalties", "Наказания", Player: Player, Instance: Server, Account: "Pilot");
        var step = NexusForms.Read(new(view, "server-ban"), "Причина", duration: input);
        var screen = NexusForms.Preview(step);
        Assert.That(step.Minutes, Is.EqualTo(minutes));
        Assert.That(NexusForms.ParseDuration(NexusForms.Duration(minutes), view), Is.EqualTo(minutes));
        Assert.That(screen.Card.Description, Does.Contain("Pilot").And.Contain(NexusForms.Duration(minutes)));
        var modal = NexusForms.Create(Button(screen, "Исправить"), "nx:test:1");
        Assert.That(modal.Component.Components.Count, Is.EqualTo(2));
        Assert.Throws<NexusNotice>(() => NexusWorkflow.Mutation(step));
        Assert.That(Json(NexusWorkflow.Mutation(Button(screen, "Заблокировать")).Body).GetProperty("Minutes").GetInt32(), Is.EqualTo(minutes));
    }

    [TestCase("0")]
    [TestCase("0 ч")]
    [TestCase("5")]
    [TestCase("-1д")]
    [TestCase("366д")]
    [TestCase("2147483647 д")]
    [TestCase("")]
    public void InvalidDurationIsNeverPermanent(string duration) =>
        Assert.Throws<NexusNotice>(() => NexusForms.ParseDuration(duration, NexusView.Home));

    private static JsonElement Penalties(bool allowed = true) => Json(new
    {
        player = Player, account = "Pilot", canModerate = new { bans = allowed }, total = 12,
        penalties = Enumerable.Range(1, 12).Select(id => new
        {
            id, kind = "Server", active = id != 2, canModify = id != 3, version = $"stamp{id}", reason = "Причина",
        }),
    });

    [Test]
    public async Task ShortcutReviewsRecordOutsideFirstSlice()
    {
        var view = new NexusView("staff/penalties", "Наказания", "player=Pilot");
        var app = new NexusWorkflow((_, path, body) =>
        {
            Assert.That(body, Is.Null);
            return path == "session" ? Ok(Session()) : Ok(Penalties());
        });
        var result = await app.Run(9, new(view, "review-pardon", "Исправлено", 9), "");
        var confirm = Button(result.Panel, "Снять наказание");
        Assert.That(confirm.View.Back?.Slice, Is.EqualTo(1));
        var payload = Json(NexusWorkflow.Mutation(confirm).Body);
        Assert.That(payload.GetProperty("ExpectedVersion").GetString(), Is.EqualTo("stamp9"));
        Assert.That(payload.GetProperty("ExpectedActor").GetString(), Is.EqualTo("a"));
        Assert.Throws<NexusNotice>(() => NexusWorkflow.Mutation(confirm with { Version = null }));
    }

    [Test]
    public void BanOptionsFollowTargetAndRecordScope()
    {
        var view = new NexusView("staff/penalties", "Наказания", Instance: Server);
        foreach (var allowed in new[] { true, false })
        {
            var data = Penalties(allowed);
            var list = Render(view, data);
            Assert.That(list.Options.Values.Any(o => o.Action == "server-ban"), Is.EqualTo(allowed));
            foreach (var id in new[] { 1, 2, 3 })
            {
                var selected = list.Options.Values.Single(o => o.View.Selected?.Id == id);
                var panel = Render(selected.View, data);
                Assert.That(panel.Options.Values.Any(o => o.Action == "pardon"), Is.EqualTo(allowed && id == 1));
                Assert.Throws<NexusNotice>(() => Render(selected.View with { Selected = new(id, "Role") }, data));
            }
        }
    }

    [Test]
    public void RoleFilterPreservesTargetAndRequiresExplicitTerm()
    {
        var list = Render(new("staff/penalties", "", Instance: Server), Penalties());
        var roles = Button(list, "Ограничить роль").View;
        var filter = NexusForms.Read(new(roles, "role-search"), "пилот&role=bad").View;
        Assert.That(filter.Path, Does.Not.Contain("&role="));
        var choices = Json(new { total = 1, roles = new[] { new { id = "Pilot", name = "Пилот" } } });
        var step = Render(filter, choices).Options.Values.Single(o => o.Action == "role-ban");
        Assert.That(step.View.Player, Is.EqualTo(Player));
        Assert.That(step.Role, Is.EqualTo("Pilot"));
        Assert.That(Render(filter with { Player = Guid.NewGuid() }, choices).Options.Values.Any(o => o.Action == "role-ban"), Is.False);
        Assert.Throws<NexusNotice>(() => NexusWorkflow.Mutation(step with { Confirm = true, Text = "Test" }));
    }

    [Test]
    public void EventWindowAndFiltersStayWithPlayerAndRound()
    {
        var view = TicketPanel().Options.Values.Single(o => o.View.Query.Contains("from=")).View;
        var query = Uri.UnescapeDataString(view.Query);
        Assert.That(query, Does.Contain($"from={Time.AddMinutes(-5):O}").And.Contain($"until={Time.AddMinutes(5):O}"));
        var filtered = NexusLogs.Filter(view, ("type", "Damaged"), ("impact", "High"));
        var older = NexusLogs.Older(filtered, 47, 100)!;
        Assert.That(older.Query, Does.Contain("before=47").And.Contain("type=Damaged").And.Contain("impact=High"));
        var next = NexusLogs.Search(older, "a&b", "10");
        Assert.That(next.Query, Does.Not.Contain("from=").And.Not.Contain("until=").And.Not.Contain("before="));
        Assert.That(next.Query, Does.Contain("round=10").And.Contain("text=a%26b").And.Contain(Player.ToString()));
        Assert.That(next.Cursors, Is.Null);
        Assert.That(next.OpenedAt, Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task EventNoteRequiresPermissionOnSelectedAccount(bool allowed)
    {
        var logs = Button(TicketPanel(), "События игрока").View;
        var records = Json(new { round = 9, records = new[] { new { id = 101, message = "Test" } } });
        var detail = Render(logs, records).Options.Values.Single(o => o.View.Selected != null);
        Assert.That(detail.View.Query, Does.Contain("before=102"));
        var app = new NexusWorkflow((_, path, _) => path switch
        {
            "session" => Ok(Session()),
            _ when path.StartsWith("staff/profile?") => Ok(new { player = Player, account = "Pilot", canModerate = new { notes = allowed } }),
            _ => Ok(records),
        });
        var result = await app.Run(5, detail, "");
        Assert.That(result.Panel.Options.Values.Any(s => s.Action == "add-note"), Is.EqualTo(allowed));
        if (allowed)
        {
            var draft = Button(result.Panel, "В заметку игрока");
            Assert.That(draft.View.Player, Is.EqualTo(Player));
            Assert.That(draft.Text, Does.Contain("№9").And.Contain("№101"));
        }
    }

    [Test]
    public void NumberAndMetricsValidateScope()
    {
        var queue = NexusView.Queue() with { Instance = Server, Round = 9 };
        var item = NexusForms.Read(new(queue, "ticket-number"), "№12");
        Assert.That(item.View.Path, Is.EqualTo("tickets/history?ticket=12"));
        Assert.That(item.View.Back, Is.EqualTo(queue));
        Assert.Throws<NexusNotice>(() => NexusForms.Read(new(queue, "ticket-number"), "-1"));
        var metrics = new NexusStep(new("staff/ticket-metrics", ""), "metrics-range");
        Assert.That(NexusForms.Read(metrics, "7", round: "20").View.Query, Is.EqualTo("fromRound=7&toRound=20"));
        Assert.Throws<NexusNotice>(() => NexusForms.Read(metrics, "7", round: "21"));
        Assert.Throws<NexusNotice>(() => NexusForms.Read(metrics, "8", round: "7"));
    }

    [Test]
    public void RoleReminderOnlyAppearsForPendingOrTrackedRoles()
    {
        var view = new NexusView("profile/progress", "Пилот", "role=Pilot");
        NexusPanel Progress(bool met, string? tracked = null) => NexusWorkspace.Render(view, Json(new
        {
            role = "Пилот", requirements = new[] { new { met, name = "Член экипажа", text = "Осталось 2 ч", requiredSeconds = 7200 } },
        }), Staff, "", new NexusPreferences(Available: true, Role: tracked));
        Assert.That(Progress(true).Options.Values.Any(o => o.Action is "track" or "untrack"), Is.False);
        Assert.That(Progress(true).Options.Values.Single(o => o.Action == "watch-job").Role, Is.EqualTo("Pilot"));
        Assert.That(Button(Progress(true, "Pilot"), "Убрать напоминание").Action, Is.EqualTo("untrack"));
        Assert.That(Button(Progress(false), "Напомнить").Role, Is.EqualTo("Pilot"));
        Assert.That(Progress(false).Card.Fields[0].Value, Does.Contain("Член экипажа").And.Contain("Осталось 2 ч"));
    }

    [Test]
    public void FullMessageIsBoundToOriginalTextAndPersonalExportStaysPrivate()
    {
        var view = new NexusView("tickets/self", "Мой ахелп");
        var text = new string('я', 530) + " конец";
        JsonElement History(string current, bool incoming) => Json(new
        {
            round = 9, instance = Server, ticket = new { id = 12, player = Player },
            total = 3, history = new[]
            {
                new { text = "Скрыто" + text, adminOnly = true },
                new { text = incoming ? "Новая реплика" : current, adminOnly = false },
                new { text = incoming ? current : "Обычная строка", adminOnly = false },
            },
        });
        var data = History(text, false);
        var screen = Render(view, data);
        var choice = screen.Options.Values.Single(o => o.View.Selected != null);
        Assert.That(Render(choice.View, History(text, true)).Card.Description, Is.EqualTo(text));
        Assert.Throws<NexusNotice>(() => Render(choice.View, History("Другая строка", true)));
        Assert.That(NexusCards.TranscriptExport(data), Does.Not.Contain("Скрыто").And.Contain("конец"));
        Assert.That(Render(view, History("Коротко", false)).Options.Values.All(o => o.View.Selected == null), Is.True);
    }

    [Test]
    public void FullQueueFitsFiveRowsAndOffersToolModals()
    {
        var view = NexusView.Queue() with { Slice = 1 };
        var data = Json(new
        {
            round = 9, instance = Server, total = 42, tickets = Enumerable.Range(1, 25).Select(id =>
                new { id, player = Player, playerName = "Pilot", waiting = true, status = "Open" }),
        });
        var panel = NexusWorkspace.Render(view, data, Staff, "", new NexusPreferences(Available: true));
        Assert.That(panel.Controls.Components.Count, Is.EqualTo(5));
        Assert.That(panel.Controls.Components.All(row => row.Components.Count <= 4), Is.True);
        var tools = panel.Controls.Components.SelectMany(r => r.Components).OfType<SelectMenuComponent>()
            .Single(menu => menu.Placeholder.Contains("инструменты"));
        var selection = tools.Options.Single(item => item.Label == "По номеру обращения");
        var store = new NexusPanels(TimeProvider.System);
        store.Keep(9, panel);
        var step = store.Take(9, tools.CustomId, selection.Value)!;
        var modal = NexusForms.Create(step, tools.CustomId + "." + selection.Value);
        Assert.That(store.Take(9, modal.CustomId, null, true)?.Action, Is.EqualTo("ticket-number"));
        Assert.That(Button(panel, "Ждут").View.Query, Is.EqualTo("filter=waiting"));
        Assert.That(Button(panel, "Уведомления").View.Route, Is.EqualTo("alerts"));
    }

    [Test]
    public async Task AccessScreenReadsOnlySessionAndDoesNotLeakKeys()
    {
        var access = Staff with { Tickets = false, Metrics = false };
        var app = new NexusWorkflow((_, path, body) =>
        {
            Assert.That(body, Is.Null);
            Assert.That(path, Is.EqualTo("session"));
            return Ok(new { instance = Server, actorKey = "private-key", access });
        });
        var result = await app.Run(5, new(new NexusView("status", "")), "");
        var content = string.Join("\n", result.Panel.Card.Fields.Select(field => field.Value));
        Assert.That(content, Does.Contain("Adminhelp").And.Contain("readmin").And.Not.Contain("private-key"));
        Assert.That(result.Panel.Options.Values.Any(o => o.View.Route == "tickets"), Is.False);
        var alerts = NexusAlerts.Render(NexusAlerts.Settings(NexusView.Profile), access, new());
        Assert.That(alerts.Options.Values.Any(o => o.Preference), Is.False);
    }
}

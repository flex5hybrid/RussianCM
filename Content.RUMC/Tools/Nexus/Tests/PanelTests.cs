using System.Net;
using System.Text.Json;
using Content.DiscordBot;
using Content.DiscordBot.Modules;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class PanelTests
{
    private static readonly Guid Server = Guid.NewGuid();
    private static readonly Guid Player = Guid.NewGuid();
    private static readonly NexusAccess Staff = new(true, true, true, true, true, true);
    private static readonly NexusAccess Personal = new(false, false, false, false, false, false);
    private const ulong Actor = 123456789012345678;
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private static object Ticket(int id, string name, bool mine = false) => new
    {
        id, player = Player, playerName = name, claimedByMe = mine, status = mine ? "Claimed" : "Open",
        preview = id switch
        {
            42 => "После посадки не открывается шлюз. Можете проверить?",
            41 => "Отряд не слышит меня по рации.",
            _ => "Подскажите, как вернуться в игру после вылета?",
        },
        answered = mine, acknowledged = mine, online = id != 40, version = $"v{id}",
        waiting = !mine || id == 41, canAssign = true, canAcknowledge = !mine,
        latestPlayerPreview = id == 41 ? "Сменил гарнитуру. Теперь слышу отряд, но меня по-прежнему не слышат." : null,
        waitingSince = Now.AddMinutes(39 - id), openedAt = Now.AddMinutes(38 - id),
        lastActivity = Now.AddSeconds(-12),
    };

    private static JsonElement Queue(int round = 5310) => Json(new
    {
        round, instance = Server, total = 3, filter = "active",
        counts = new { active = 3, waiting = 3, mine = 1, open = 2, closed = 6 },
        tickets = new[] { Ticket(42, "Mistral"), Ticket(41, "Rook", true), Ticket(40, "Lynx") },
    });

    private static JsonElement Detail(bool mine = true, int round = 5310) => Json(new
    {
        round, instance = Server, total = 3, ticket = Ticket(42, "Mistral", mine),
        history = new object[]
        {
            new { body = "Проверяю журнал стыковки.", kind = "staff", authorName = "Delta", adminOnly = true, sentAt = Now.AddSeconds(-12) },
            new { body = "Принял. Ты сейчас у северного шлюза?", kind = "staff", authorName = "Delta", author = Guid.NewGuid(), sentAt = Now.AddMinutes(-1) },
            new { body = "После посадки не открывается шлюз. Можете проверить?", kind = "player", authorName = "Mistral", author = Player, sentAt = Now.AddMinutes(-2) },
        },
    });

    private static JsonElement Profile() => Json(new
    {
        account = "Mistral", linked = true, overallSeconds = 268950, totalTrackers = 5,
        trackers = new[]
        {
            new { id = "AU14JobGOVFORPlatoonCorpsman", seconds = 100540 },
            new { id = "AU14JobGOVFORDSPilot", seconds = 76780 },
            new { id = "AU14JobGOVFORSquadRifleman", seconds = 42700 },
            new { id = "CMUJobGOVFORDroneOperator", seconds = 3190 },
        },
        characters = new[] { new { id = 3, slot = 1, selected = true, name = "Алекс Морган", species = "Human" },
            new { id = 5, slot = 2, selected = false, name = "Эш Коул", species = "Human" } },
    });

    private static NexusPanel Render(NexusView view, JsonElement payload, NexusAccess? access = null)
        => NexusWorkspace.Render(view, payload, access ?? Staff, "");

    private static IEnumerable<IMessageComponent> Items(NexusPanel panel) =>
        panel.Controls.Components.SelectMany(row => row.Components);

    internal static NexusStep? Find(NexusPanel panel, string label)
    {
        var button = Items(panel).OfType<ButtonComponent>().SingleOrDefault(b => b.Label == label);
        if (button != null)
            return panel.Options[button.CustomId.Split(':')[2]];
        foreach (var menu in Items(panel).OfType<SelectMenuComponent>())
            if (menu.Options.SingleOrDefault(o => o.Label == label) is { } option)
                return panel.Options[$"{menu.CustomId.Split(':')[2]}.{option.Value}"];
        return null;
    }

    private static NexusStep Button(NexusPanel panel, string label) =>
        Find(panel, label) ?? throw new AssertionException("Нет перехода " + label);

    private static void Valid(NexusPanel panel)
    {
        Assert.That(panel.Card.Length, Is.LessThanOrEqualTo(6000));
        Assert.That(panel.Controls.Components.Count, Is.InRange(1, 5));
        foreach (var row in panel.Controls.Components)
        {
            Assert.That(row.Components.Count, Is.InRange(1, 5));
            foreach (var item in row.Components)
            {
                if (item is SelectMenuComponent menu)
                {
                    Assert.That(row.Components.Count, Is.EqualTo(1));
                    Assert.That(menu.Options.Count, Is.InRange(1, 25));
                }
                if (item.CustomId == null)
                    continue;
                Assert.That(item.CustomId.Length, Is.LessThanOrEqualTo(100));
                Assert.That(item.CustomId, Does.Not.Contain(Player.ToString("N")).And.Not.Contain(Actor.ToString()));
            }
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task LandingUsesGameAccess(bool staff)
    {
        var requests = new List<string>();
        var app = new NexusWorkflow((user, path, body) =>
        {
            Assert.That(user, Is.EqualTo(Actor));
            Assert.That(body, Is.Null);
            requests.Add(path);
            var data = path == "session" ? Json(new { instance = Server, access = staff ? Staff : Personal })
                : staff ? Queue() : Profile();
            return Task.FromResult((HttpStatusCode.OK, data.GetRawText()));
        });
        var result = await app.Run(Actor, new(NexusView.Home), "");
        Valid(result.Panel);
        Assert.That(requests, Is.EqualTo(new[] { "session", staff ? "tickets?filter=active" : "profile/self" }));
        Assert.That(result.Panel.Options.Values.Any(o => o.View.Route.StartsWith("staff/")), Is.EqualTo(staff));
        if (!staff)
            Assert.That(Button(result.Panel, "Допуск к ролям").View.Route, Is.EqualTo("profile/roles"));
    }

    [Test]
    public void NavigationIsPrivateAndSingleUse()
    {
        var panel = Render(NexusView.Queue(), Queue());
        Assert.That(panel.Card.Fields[0].Value, Does.Contain("не открывается шлюз"));
        Assert.That(panel.Card.Fields[1].Value, Does.Contain("Сменил гарнитуру").And.Not.Contain("по рации"));
        var menu = Items(panel).OfType<SelectMenuComponent>().Single(m => m.Placeholder == "Открыть обращение");
        var panels = new NexusPanels(TimeProvider.System);
        panels.Keep(Actor, panel);
        Assert.That(panels.Take(Actor + 1, menu.CustomId, "1"), Is.Null);
        Assert.That(panels.Take(Actor, menu.CustomId, "700"), Is.Null);
        var selected = panels.Take(Actor, menu.CustomId, "1")!;
        Assert.That(panels.Take(Actor, menu.CustomId, "1"), Is.Null);
        Assert.That(selected.View.Ticket, Is.EqualTo(42));
        Assert.That(selected.View.Instance, Is.EqualTo(Server));
        Assert.That(selected.View.Player, Is.EqualTo(Player));
        Assert.Throws<NexusNotice>(() => Render(selected.View with { Round = 5311 }, Detail()));
        Assert.Throws<NexusNotice>(() => Render(selected.View with { Instance = Guid.NewGuid() }, Detail()));
        Assert.Throws<NexusNotice>(() => Render(selected.View with { Player = Guid.NewGuid() }, Detail()));
    }

    // CMU14 method. The initial lobby has no round number yet.
    [Test]
    public void LobbyHasTheSameLabelInQueueConversationAndPreview()
    {
        var queue = Render(NexusView.Queue(), Queue(0));
        var detail = Render(new("tickets/history", ""), Detail(round: 0));
        var preview = NexusForms.Preview(Button(detail, "Ответить игроку") with { Text = "Проверка" });
        Assert.That(queue.Card.Author?.Name, Does.Contain("Лобби"));
        Assert.That(detail.Card.Author?.Name, Does.Contain("Лобби"));
        Assert.That(preview.Card.Description, Does.Contain("Лобби").And.Not.Contain("№0"));
    }

    // CMU14 method. The audience must be clear before and after entering text.
    [TestCase(true)]
    [TestCase(false)]
    public void PrivateNoteIsSeparatedFromPlayerReply(bool mine)
    {
        var desk = Render(new("tickets/history", ""), Detail(mine));
        var rows = desk.Controls.Components.ToArray();
        Assert.That(rows[0].Components.OfType<ButtonComponent>().Any(b => b.Label == "Ответить игроку"), Is.True);
        Assert.That(rows[1].Components.OfType<ButtonComponent>().Any(b => b.Label == "Служебный комментарий"), Is.True);
        var reply = NexusForms.Preview(Button(desk, "Ответить игроку") with { Text = "Ответ" });
        var note = NexusForms.Preview(Button(desk, "Служебный комментарий") with { Text = "Заметка" });
        Assert.That(reply.Card.Color, Is.Not.EqualTo(note.Card.Color));
        Assert.That(note.Card.Description, Does.Contain("Игрок этот комментарий не увидит"));
    }

    [TestCase("Ответить игроку", "reply")]
    [TestCase("Служебный комментарий", "comment")]
    [TestCase("Закрыть", "close")]
    [TestCase("Передать", "assign")]
    public async Task ModalRequiresExplicitConfirmation(string label, string action)
    {
        var desk = Render(new("tickets/history", ""), Detail());
        var store = new NexusPanels(TimeProvider.System);
        store.Keep(Actor, desk);
        var button = Items(desk).OfType<ButtonComponent>().SingleOrDefault(b => b.Label == label);
        var menu = Items(desk).OfType<SelectMenuComponent>().Single();
        var option = button == null ? menu.Options.Single(o => o.Label == label).Value : null;
        var customId = button?.CustomId ?? menu.CustomId;
        var form = NexusForms.Create(store.Take(Actor, customId, option)!, option == null ? customId : $"{customId}.{option}");
        Assert.That(store.Take(Actor + 1, form.CustomId, null, true), Is.Null);
        var request = NexusForms.Read(store.Take(Actor, form.CustomId, null, true)!, " Проверка\nтекста ");
        Assert.That(store.Take(Actor, form.CustomId, null, true), Is.Null);
        Assert.Throws<NexusNotice>(() => NexusWorkflow.Mutation(request));
        var writes = 0;
        var app = new NexusWorkflow((user, path, body) =>
        {
            if (body != null)
            {
                Assert.That(path, Is.EqualTo("tickets/action"));
                var data = Json(body);
                Assert.That(data.GetProperty("Action").GetString(), Is.EqualTo(action));
                Assert.That(data.GetProperty("Player").GetGuid(), Is.EqualTo(Player));
                Assert.That(data.GetProperty("Instance").GetGuid(), Is.EqualTo(Server));
                Assert.That(data.GetProperty("Text").GetString(), Is.EqualTo("Проверка текста"));
                Assert.That(data.GetProperty("Confirmed").GetBoolean(), Is.True);
                writes++;
                return Task.FromResult((HttpStatusCode.OK, "{}"));
            }
            return Task.FromResult((HttpStatusCode.OK, path == "session"
                ? Json(new { instance = Server, access = Staff }).GetRawText() : Detail().GetRawText()));
        });
        var preview = (await app.Run(Actor, request, "")).Panel;
        Valid(preview);
        var edit = Button(preview, "Исправить");
        Assert.That(edit.Text, Is.EqualTo("Проверка текста"));
        Assert.That(edit.UsesForm, Is.True);
        Assert.That(edit.Writes, Is.False);
        Assert.That(writes, Is.Zero);
        store.Keep(Actor, preview);
        var confirm = Items(preview).First().CustomId;
        var step = store.Take(Actor, confirm, null)!;
        Assert.That(store.Take(Actor, confirm, null), Is.Null);
        var result = await app.Run(Actor, step, "");
        Assert.That(result.Status, Is.Not.Empty);
        Assert.That(writes, Is.EqualTo(1));
        Assert.That(result.Panel.Card.Title, Does.Contain("42"));
    }

    [Test]
    public void NoteActionsKeepRevisionAndRejectNonNotes()
    {
        var view = new NexusView("staff/notes", "Заметки", Instance: Server);
        var data = Json(new
        {
            account = "Mistral", player = Player, total = 4, canModerate = new { notes = true },
            notes = new[] { "Note", "Ban", "Watchlist", "Message" }.Select(kind =>
                new { id = 1, kind, deleted = false, message = "Текст", author = "Admin", lastEditedAt = Now, createdAt = Now.AddHours(-2) }),
        });
        var panel = Render(view, data);
        Valid(panel);
        var menu = Items(panel).OfType<SelectMenuComponent>().Single();
        Assert.That(menu.Options.Count, Is.EqualTo(4));
        foreach (var other in panel.Options.Values.Where(o => o.View.Selected is { Kind: not "Note" }))
            Assert.That(Render(other.View, data).Options.Values.All(o => !o.UsesForm), Is.True);
        var panels = new NexusPanels(TimeProvider.System);
        panels.Keep(Actor, panel);
        var detail = Render(panels.Take(Actor, menu.CustomId, "1")!.View, data);
        panels.Keep(Actor, detail);
        var control = Items(detail).OfType<ButtonComponent>().Single(b => b.Label == "Исправить");
        var step = panels.Take(Actor, control.CustomId, null)!;
        Assert.That(step.Text, Is.EqualTo("Текст"));
        Assert.That(step.NoteId, Is.EqualTo(1));
        Assert.That(Button(detail, "В архив").Revision, Is.EqualTo(Now));
        var form = NexusForms.Create(step, control.CustomId);
        Assert.That(panels.Take(Actor, form.CustomId, null, true), Is.EqualTo(step));
        var change = NexusWorkflow.Mutation(step with { Text = "Исправлено", Confirm = true });
        Assert.That(change.Path, Is.EqualTo("staff/moderation"));
        Assert.That(Json(change.Body).GetProperty("Revision").GetDateTimeOffset(), Is.EqualTo(Now));
    }

    [Test]
    public void HistoryDoesNotSkipLastItemOfApiPage()
    {
        var view = new NexusView("tickets/self", "Моё обращение");
        var data = Json(new { ticket = new { id = 2 }, round = 42, instance = Server, total = 26,
            history = Enumerable.Range(1, 25).Select(n => new { text = $"line-{n}", fromMe = true }) });
        var rows = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            var panel = Render(view, data, Personal);
            Valid(panel);
            rows.AddRange(panel.Card.Fields.Select(f => f.Value));
            view = Button(panel, "Старее →").View;
        }
        Assert.That(rows, Is.EqualTo(Enumerable.Range(1, 25).Select(n => $"line-{n}")));
        Assert.That(view.Page, Is.EqualTo(1));
        Assert.That(view.Slice, Is.Zero);
    }

    [Test]
    public void LogsUseLastVisibleIdAndPreserveFilter()
    {
        var view = new NexusView("staff/logs", "Журнал", $"player={Player:D}&text=Alpha%26Bravo");
        var data = Json(new { round = 55, records = Enumerable.Range(1, 100).Reverse().Select(id => new { id, message = "Test" }) });
        var first = Render(view, data);
        Valid(first);
        var next = Button(first, "Старее →").View;
        Assert.That(next.Query, Does.Contain("round=55&before=96").And.Contain("text=Alpha%26Bravo").And.Contain(Player.ToString()));
        Assert.That(Button(Render(next, data), "← Новее").View.Query, Does.Not.Contain("before="));
        Assert.That(Button(Render(next, data), "Сбросить поиск").View.Query, Is.EqualTo($"round=55&player={Player:D}"));
    }

    [Test]
    public async Task DiscordCanRegisterBothEntryPoints()
    {
        using var client = new DiscordSocketClient();
        using var service = new InteractionService(client);
        if (!NexusGateway.TryCreate("http://127.0.0.1:1/", new string('x', 32), "1", out var gateway))
            throw new InvalidOperationException();
        using var provider = new ServiceCollection().AddSingleton(gateway)
            .AddSingleton(new NexusSubscriptions(client, gateway)).BuildServiceProvider();
        await service.AddModuleAsync<NexusModule>(provider);
        await service.AddModuleAsync<NexusMemberModule>(provider);
        Assert.That(service.SlashCommands.Any(item => item.Name == "panel"), Is.True);
        var names = service.SlashCommands.Select(item => item.Name).ToArray();
        Assert.That(names, Has.Length.EqualTo(25));
        Assert.That(names.Distinct().Count(), Is.EqualTo(names.Length));
        Assert.That(new[] { "activity", "career", "cases", "guide", "server" }, Is.SubsetOf(names));
        Assert.That(service.ContextCommands.Any(item => item.Name == NexusMemberModule.Name), Is.True);
    }

    [Test]
    public void NotificationsIgnoreRestartsAndRoundNumbers()
    {
        static string Hash(int round, string text) => NexusSubscriptions.VisibleFingerprint(Json(new
        {
            round, instance = Guid.NewGuid(), ticket = new { id = 42 }, history = new[] { new { text } },
        }).GetRawText(), true);
        Assert.That(Hash(5, "ok"), Is.EqualTo(Hash(6, "ok")));
        Assert.That(Hash(5, "ok"), Is.Not.EqualTo(Hash(5, "new")));
        Assert.That(NexusSubscriptions.VisibleFingerprint("""{"ticket":null,"round":7}""", true), Is.Empty);
    }

    [Test]
    public void PersonalExportsNeverIncludeStaffComments()
    {
        var data = Json(new { ticket = new { id = 42 }, history = new[]
        {
            new { text = "private", adminOnly = true }, new { text = "visible", adminOnly = false },
        }});
        Assert.That(NexusCards.TranscriptExport(data), Does.Contain("visible").And.Not.Contain("private"));
        var panel = Render(new("tickets/self", "Личное"), data, Personal);
        Assert.That(panel.Card.Fields.Single().Value, Is.EqualTo("visible"));
    }

    [Test]
    public void SearchTakesOneInputAndKeepsUserValuesOutOfUrls()
    {
        var request = new NexusStep(NexusView.Queue(), "find");
        Assert.That(NexusForms.Create(request, "nx:test:1").Component.Components.Count, Is.EqualTo(3));
        Assert.Throws<NexusNotice>(() => NexusForms.Read(request, "a", "b"));
        Assert.Throws<NexusNotice>(() => NexusForms.Read(request, "", round: "-5"));
        var result = NexusForms.Read(request, "", "Имя&x=3").View;
        Assert.That(result.Query, Does.Contain("char%3A").And.Not.Contain("&x="));
        Assert.That(NexusForms.Read(request, "", round: "42").View.Query, Is.EqualTo("q=round%3A42"));
    }

    [Test]
    public async Task NeverRetryUncertainWrites()
    {
        var step = Button(Render(new("tickets/history", ""), Detail(false)), "Взять");
        var calls = 0;
        var app = new NexusWorkflow((actor, path, body) =>
        {
            if (path == "session" && body == null)
                return Task.FromResult((HttpStatusCode.OK, Json(new { instance = Server, access = Staff }).GetRawText()));
            Assert.That(path, Is.EqualTo("tickets/action"));
            calls++;
            throw new TaskCanceledException();
        });
        var result = await app.Run(Actor, step, "");
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(result.Panel.Options.Values.All(s => !s.Writes), Is.True);
        Assert.That(result.Panel.Card.Description, Does.Contain("перед повторной отправкой"));
    }

    [Test]
    public void EmptyAndClosedQueuesHaveNoInvalidControls()
    {
        var empty = Render(NexusView.Queue(), Json(new { instance = Server, round = 5310, total = 0, tickets = Array.Empty<object>() }));
        Valid(empty);
        Assert.That(Items(empty).OfType<SelectMenuComponent>().Any(m => m.Placeholder == "Открыть обращение"), Is.False);
        Assert.That(empty.Options.Values.Any(o => o.Action == "ticket-number"), Is.True);
        var closed = Render(new("tickets/history", ""), Json(new { instance = Server, round = 5310, total = 0,
            ticket = new { id = 42, status = "Closed", player = Player }, history = Array.Empty<object>() }));
        Valid(closed);
        Assert.That(closed.Options.Values.Where(o => o.UsesForm).Select(o => o.Action), Is.EqualTo(new[] { "reopen" }));
    }

    [Test]
    public void ExpiredConfirmationCannotSend()
    {
        var clock = new TestClock();
        var panels = new NexusPanels(clock);
        var screen = NexusForms.Preview(Button(Render(new("tickets/history", ""), Detail()), "Закрыть") with { Text = "Готово" });
        panels.Keep(Actor, screen);
        clock.Advance();
        Assert.That(panels.Take(Actor, Items(screen).First().CustomId, null), Is.Null);
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _time = Now;
        public override DateTimeOffset GetUtcNow() => _time;
        internal void Advance() => _time = _time.AddMinutes(2);
    }

    [Test]
    public void PreviewScreens()
    {
        var preferences = new NexusPreferences(Available: true);
        var queue = NexusWorkspace.Render(NexusView.Queue(), Queue(), Staff, "", preferences);
        var issue = Render(queue.Options.Values.First(o => o.View.Ticket == 42).View, Detail());
        var note = NexusForms.Preview(Button(issue, "Ответить игроку") with { Text = "Спасибо, проверил. Попробуй ещё раз открыть шлюз изнутри." });
        var profile = NexusWorkspace.Render(NexusView.Profile, Profile(), Personal, "", preferences);
        var role = NexusWorkspace.Render(new("profile/progress", "Условия роли", "role=AU14JobGOVFORDSPilot", Back: new("profile/career", "Карьера")),
            Json(new { role = "Пилот десантного челнока", roleId = "AU14JobGOVFORDSPilot", whitelisted = true,
                whitelistEnabled = true, hasAccess = false, canApply = true, govforTraining = true,
                requirements = new object[] { new { name = "Стрелок", met = true, requiredSeconds = 36000 },
                    new { name = "Член экипажа", met = false, requiredSeconds = 18000, currentSeconds = 13200, text = "Осталось 1 ч 20 мин" } } }), Personal, "", preferences);
        var account = Render(Button(issue, "Профиль игрока").View, Json(new
        {
            account = "Mistral", online = true, player = Player, overallSeconds = 268950, lastSeen = Now.AddHours(-1),
            canModerate = new { notes = true, bans = true }, currentCharacter = "Алекс Морган", currentRole = "Пилот десантного челнока",
            rounds = new[] { new { round = 5309, planet = "AUPlanetLV759", preset = "DistressSignal", winner = "Govfor" } },
            characters = new[] { new { name = "Алекс Морган", species = "Human" } },
            trackers = new[] { new { id = "AU14JobGOVFORDSPilot", seconds = 76780 } },
        }));

        var samples = new[] { ("Очередь", queue), ("Обращение", issue), ("Ответ игроку", note),
            ("Профиль игрока", account), ("Личный кабинет", profile), ("Допуск к роли", role),
            ("Уведомления", NexusAlerts.Render(NexusAlerts.Settings(NexusView.Queue()), Staff, preferences)),
            ("Журнал событий", Render(issue.Options.Values.Single(s => s.View.Query.Contains("from=")).View,
                Json(new { round = 5310, records = new[]
                {
                    new { id = 847, date = Now, typeName = "InteractUsing", impact = -1, message = "Алекс Морган использует карту доступа на шлюзе" },
                    new { id = 843, date = Now.AddSeconds(-20), typeName = "Pickup", impact = -1, message = "Алекс Морган поднимает карту доступа" },
                }}))),
            ("Подтверждение ограничения", NexusForms.Preview(new(Button(account, "Наказания").View, "role-ban",
                "Нарушение правил полёта в раунде №5310", Role: "Pilot", RoleName: "Пилот десантного челнока", Minutes: 1440))),
            ("Мой доступ", NexusStatus.Render(new("status", "Мой доступ"), Staff, TimeSpan.FromMilliseconds(42))) }
            .Concat(PortalTests.Samples()).ToArray();
        foreach (var (_, screen) in samples)
            Valid(screen);
        var preview = samples.Select(s => new
        {
            name = s.Item1, author = s.Item2.Card.Author?.Name, title = s.Item2.Card.Title, description = s.Item2.Card.Description,
            portrait = s.Item2.Portrait,
            fields = s.Item2.Card.Fields.Select(f => new { name = f.Name, value = f.Value }),
            footer = s.Item2.Card.Footer?.Text, color = $"#{s.Item2.Card.Color?.RawValue:X6}",
            rows = s.Item2.Controls.Components.Select(row => row.Components.Select(component => component switch
            {
                ButtonComponent b => new { label = b.Label, style = b.Style.ToString(), options = Array.Empty<string>() },
                SelectMenuComponent m => new { label = m.Placeholder, style = "Menu", options = m.Options.Select(o => o.Label).ToArray() },
                _ => throw new InvalidOperationException(),
            })),
        });
        File.WriteAllText(Path.Combine(TestContext.CurrentContext.WorkDirectory, "nexus-preview.json"), JsonSerializer.Serialize(preview));
    }
}

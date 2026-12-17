using System.Net;
using System.Text.Json;
using Content.DiscordBot;
using Content.DiscordBot.Modules;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class PortalTests
{
    private static readonly Guid Instance = Guid.NewGuid();
    private static readonly NexusAccess Player = new(false, false, false, false, false, false);
    private static readonly NexusView Home = NexusView.Profile with { Instance = Instance, ActorKey = "mine" };
    private static readonly NexusView Ticket = new("tickets/self", "Мой ахелп", Back: Home);
    private static readonly NexusView Week = new("profile/activity", "Статистика", "days=7", Back: Home);
    private static readonly NexusView Role = new("profile/career", "Карьера", Back: Home);
    private static readonly NexusView Rules = new("project", "Правила RuCM", "section=rules", Back: Home);
    private static readonly NexusView Person = new("profile/character", "Персонаж", "slot=1&id=3",
        Selected: new(3, "character"), Back: Home with { Characters = true });

    private static NexusPanel Show(NexusView view, object data) =>
        NexusWorkspace.Render(view, JsonSerializer.SerializeToElement(data), Player, "", new NexusPreferences(Available: true));

    private static NexusStep Select(NexusPanel panel, string title) =>
        PanelTests.Find(panel, title) ?? throw new AssertionException("Нет перехода " + title);

    private static object Messages(int id, string version, bool blocked = false, bool closed = false) => new
    {
        instance = Instance, actorKey = "mine", round = 5310, canWrite = !blocked,
        writeBlockedReason = blocked ? "server-ban" : null, total = id > 0 ? 2 : 0,
        ticket = id == 0 ? null : new { id, version, status = closed ? "Closed" : "Claimed", answered = true, waiting = false },
        history = id == 0 ? [] : new object[]
        {
            new { text = "Проверил шлюз. Попробуй открыть его изнутри и напиши, получилось ли.", fromMe = false, acknowledged = false },
            new { text = "После посадки не открывается шлюз. Можете проверить?", fromMe = true, acknowledged = false },
        },
    };

    [TestCase(0, false, false)]
    [TestCase(42, false, false)]
    [TestCase(42, true, false)]
    [TestCase(42, false, true)]
    public async Task OwnTicketOnlyWritesAfterReviewAndKeepsDraftOnConflict(int id, bool closed, bool conflict)
    {
        var posts = 0;
        var workflow = new NexusWorkflow((actor, path, payload) =>
        {
            Assert.That(actor, Is.EqualTo(55UL));
            if (path == "session")
                return Task.FromResult((HttpStatusCode.OK, JsonSerializer.Serialize(new { instance = Instance, actorKey = "mine", access = Player })));
            if (path == "tickets/self")
                return Task.FromResult((HttpStatusCode.OK, JsonSerializer.Serialize(posts == 0
                    ? Messages(id, "old", closed: closed) : Messages(42, "new"))));
            Assert.That(path, Is.EqualTo("tickets/self/reply"));
            var body = JsonSerializer.SerializeToElement(payload);
            Assert.That(body.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(new[] {
                "Instance", "Round", "Id", "ExpectedActor", "ExpectedVersion", "OperationId", "Text" }));
            Assert.That(body.GetProperty("Id").GetInt32(), Is.EqualTo(id));
            Assert.That(body.GetProperty("ExpectedActor").GetString(), Is.EqualTo("mine"));
            Assert.That(body.GetProperty("ExpectedVersion").GetString(), Is.EqualTo(id == 0 ? "0" : "old"));
            Assert.That(body.GetProperty("Text").GetString(), Is.EqualTo("Шлюз не открывается"));
            posts++;
            return Task.FromResult((conflict ? HttpStatusCode.Conflict : HttpStatusCode.OK, """{"staffOnline":true}"""));
        });
        async Task<NexusResult> Run(NexusStep step) => await workflow.Run(55, step, "");
        var entry = Select((await Run(new(Ticket))).Panel, id == 0 || closed ? "Новое обращение" : "Написать");
        Assert.That(NexusForms.Create(entry, "nx:panel:0").Title, Does.Contain("администрации"));
        var preview = await Run(NexusForms.Read(entry, "Шлюз не открывается"));
        Assert.That(posts, Is.Zero);
        var receipt = await Run(Select(preview.Panel, "Отправить"));
        Assert.That(posts, Is.EqualTo(1));
        if (conflict)
        {
            var draft = Select(receipt.Panel, "Мой черновик");
            Assert.That(draft.Text, Is.EqualTo("Шлюз не открывается"));
            Assert.That(draft.View.Version, Is.EqualTo("new"));
            Assert.That(draft.Confirm, Is.False);
        }
        else
            Assert.That(receipt.Status, Does.Contain("сохранено"));
    }

    [Test]
    public void BlockedUserCanReadAndAppealButCannotWrite()
    {
        var panel = Show(Ticket, Messages(42, "v1", blocked: true));
        Assert.That(panel.Card.Fields.Any(f => f.Name.StartsWith("Ты") && f.Value.Contains("После посадки")), Is.True);
        Assert.That(panel.Card.Fields.Any(f => f.Name.StartsWith("Администрация") && f.Value.Contains("Проверил шлюз")), Is.True);
        Assert.That(panel.Options.Values.Any(step => step.Action == "player-reply"), Is.False);
        Assert.That(Select(panel, "Перейти к наказаниям").View.Route, Is.EqualTo("penalties/self"));
        Assert.Throws<NexusNotice>(() => Show(Ticket with { ActorKey = "different" }, Messages(42, "v1")));
    }

    [Test]
    public void InitialLobbyTicketCannotMoveIntoAnotherRound()
    {
        var data = new { instance = Instance, actorKey = "mine", round = 0, canWrite = true,
            ticket = (object?)null, history = Array.Empty<object>(), total = 0 };
        var panel = Show(Ticket, data);
        var step = Select(panel, "Новое обращение");
        Assert.That(NexusWorkflow.Mutation(step with { Text = "Вопрос", Confirm = true }).Path, Is.EqualTo("tickets/self/reply"));
        Assert.Throws<NexusNotice>(() => Show(step.View, Messages(0, "")));
    }

    [Test]
    public void PublicSearchShowsOnlyApprovedSectionsAndNoPrivateFields()
    {
        var home = Show(Home, new { account = "Orion" });
        var search = Select(home, "Открытый профиль игрока");
        Assert.That(search.UsesForm, Is.True);
        var view = NexusForms.Read(search, "A&B").View;
        Assert.That(view.Path, Is.EqualTo("profile/public?name=A%26B"));
        Assert.That(Show(view, new { account = "Orion", playtimeSeconds = 1200 }).Card.Fields, Is.Empty);
        var panel = Show(view, new { account = "Orion", playtimeSeconds = 1200, rounds30 = 4,
            characters = new[] { new { name = "Alex", species = "Человек", biography = "secret" } },
            roles = new[] { new { name = "Стрелок", seconds = 1200, id = "secret" } } });
        Assert.That(panel.Card.Fields.Length, Is.EqualTo(3));
        Assert.That(panel.Card.Fields.Any(field => field.Value.Contains("secret")), Is.False);
        Assert.That(Select(panel, "Другой профиль").Action, Is.EqualTo("public-search"));
    }

    private static object Activity(int days = 7, int missing = 0) => new
    {
        days, timeline = Enumerable.Range(0, 2 * days).Select(i => new
        {
            date = new DateOnly(2026, 12, 17).AddDays(i - 2 * days + 1), rounds = i < days ? 1 : i % 4,
            seconds = i < missing ? (long?)null : (i < days ? 1800 : 1800 * (i % 5)),
        }),
        favorites = new[]
        {
            new { id = "Pilot", name = "Пилот десантного челнока", seconds = 76780 },
            new { id = "Rifleman", name = "Стрелок", seconds = 42700 },
            new { id = "Drone", name = "Оператор БПЛА", seconds = 3190 },
        },
    };

    [TestCase(7)]
    [TestCase(30)]
    public void OnlyCompareCompletePeriods(int days)
    {
        var present = Show(Week, Activity(days));
        Assert.That(present.Card.Fields[0].Value, Does.Contain("Время"));
        var sparse = Show(Week, Activity(days, days + 2));
        Assert.That(sparse.Card.Fields[0].Value, Does.Not.Contain("Время"));
        Assert.That(sparse.Card.Fields[1].Value, Does.Contain("пропуск"));
        Assert.That(Select(sparse, "30 дней").View.Path, Is.EqualTo("profile/activity?days=30"));
        Assert.That(Show(Week, Activity(days, days * 2)).Card.Description, Does.Not.Contain("В игре"));
        Assert.Throws<JsonException>(() => Show(Week, Activity(90)));
    }

    private static object Career() => new
    {
        readyCount = 12, pendingCount = 6,
        next = new[] { new { id = "AU14JobGOVFORDSPilot", name = "Пилот десантного челнока", percent = 86, access = false },
            new { id = "Medic", name = "Полевой медик", percent = 65, access = true } },
        ready = new[] { new { id = "Drone", name = "Оператор БПЛА", played = 0 } },
        review = new[] { new { id = "Leader", name = "Командир отделения" } },
    };

    [Test]
    public void FromCareerToTrainingAndRole()
    {
        var panel = Show(Role, Career());
        Assert.That(panel.Card.Fields[0].Value, Does.Contain("86%").And.Contain("нужен допуск"));
        Assert.That(Select(panel, "Полевой медик").View.Path, Is.EqualTo("profile/progress?role=Medic"));
        var training = Select(panel, "Курсы GOVFOR").View;
        Assert.That(training.Path, Is.EqualTo("project?section=guide"));
        Assert.That(Select(Show(training, new { section = "guide", items = Array.Empty<object>() }), "К карьере").View,
            Is.EqualTo(Role));
    }

    [Test]
    public void ReadOwnSlotAndRejectReplacedOrMalformedPortrait()
    {
        var main = Show(Home, new { account = "Mistral", characters = new[] { new { id = 3, slot = 1, name = "Alex" } } });
        var list = Select(main, "Персонажи").View;
        var detail = Select(Show(list, new { characters = new[] { new { id = 3, slot = 1, name = "Alex" } } }), "2 · Alex").View;
        Assert.That(detail.Path, Is.EqualTo(Person.Path));
        Assert.Throws<NexusNotice>(() => Show(detail, new { id = 4 }));
        var screen = Show(detail, new { id = 3, name = "@everyone", eyeColor = "#339999",
            biography = new string('*', 1500), portrait = "not a PNG" });
        Assert.That(screen.Card.Fields[0].Value, Does.Contain("бирюзовый"));
        Assert.That(screen.Portrait, Is.Null);
        Assert.That(screen.Card.Title, Does.Not.Contain("@everyone"));
        Assert.That(screen.Card.Fields.Last().Value.Length, Is.LessThanOrEqualTo(1024));
        Assert.That(Select(screen, "Далее →").View.Slice, Is.EqualTo(1));
        var png = new byte[32];
        new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(png, 0);
        Assert.That(Show(detail, new { id = 3, name = "Alex", portrait = png }).Card.Thumbnail?.Url,
            Is.EqualTo("attachment://nexus-portrait.png"));
    }

    private static object Books() => new
    {
        section = "rules", page = 0, total = 27,
        items = new[] { new { id = "1.xml", title = "Общие положения" }, new { id = "2.xml", title = "Общение в игре" },
            new { id = "3.xml", title = "Отыгрыш персонажа" }, new { id = "4.xml", title = "Взаимодействие с администрацией" } },
    };

    [Test]
    public void SearchAndReturnToSamePageOnlyFollowProjectLinks()
    {
        var query = NexusForms.Read(Select(Show(Rules, Books()), "Поиск"), "A&B").View;
        Assert.That(query.Query, Is.EqualTo("section=rules&q=A%26B"));
        var current = query with { Page = 4 };
        var book = Select(Show(current, Books()), "1 · Общие положения").View;
        Assert.That(book.Path, Is.EqualTo("project?section=rules&id=1.xml"));
        var article = Show(book, new { section = "rules", id = "1.xml", title = "Правила", text = "Текст", pages = 2,
            link = "https://example.com/flex5hybrid/RussianCM/pull/1" });
        Assert.That(Select(article, "К списку").View, Is.EqualTo(current));
        Assert.That(Select(article, "Далее →").View.Page, Is.EqualTo(1));
        Assert.That(article.Controls.Components.Count, Is.EqualTo(2));
        var linked = Show(book, new { section = "rules", id = "1.xml", title = "Правила", text = "См. также", pages = 1,
            related = new[] { new { id = "2.xml", title = "Язык" } } });
        var related = Select(linked, "Язык").View;
        Assert.That(related.Path, Is.EqualTo("project?section=rules&id=2.xml"));
        Assert.That(related.Back, Is.EqualTo(current));
    }

    internal static (string, NexusPanel)[] Samples()
    {
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "nexus-sample.png");
        var live = Show(NexusLive.Server(Home), new
        {
            round = 5310, phase = "round", mode = "Восстание", mapName = "Лазарус", seconds = 4500,
            online = 86, capacity = 120, joining = true, total = 3,
            jobs = new[] { new { id = "Rifleman", name = "Стрелок", open = true, slots = 7 },
                new { id = "Medic", name = "Полевой медик", open = true, slots = 2 },
                new { id = "Drone", name = "Оператор БПЛА", open = true, slots = 1 } },
        });
        var character = Show(Person, new
        {
            id = 3, name = "Алекс Морган", species = "Human", age = 27, selected = true,
            hair = "Афро", hairColor = "#613837", eyeColor = "#339999", jobs = new[] { "Стрелок", "Полевой медик" },
            biography = "Вырос на орбитальной станции. После двух лет в спасательном отряде перевёлся в морскую пехоту.",
            portrait = File.Exists(path) ? File.ReadAllBytes(path) : null,
        });
        var appeal = new { id = 73, version = 2, status = "open", subject = "Ограничение роли №15", kind = "appeal",
            history = new[] { new { action = "case-answer", text = "Уточни время посадки и позывной отряда." },
                new { action = "case-appeal", text = "Прошу проверить журнал стыковки. Во время посадки я выполнял приказ командира." } } };
        var requests = Show(NexusCases.List(Home, false), new { instance = Instance, cases = new object[] { appeal,
            new { id = 70, status = "approved", subject = "Командир отделения", kind = "role" } } });
        var detail = Show(requests.Options.Values.Single(o => o.View.Selected?.Id == 73).View,
            new { instance = Instance, cases = new[] { appeal } });
        var publicProfile = Show(new("profile/public", "Открытый профиль", Back: Home), new
        {
            account = "Rook", playtimeSeconds = 176520, rounds30 = 14,
            characters = new[] { new { name = "Марк Отис", species = "Человек" } },
            roles = new[] { new { name = "Стрелок", seconds = 44851 }, new { name = "Медик", seconds = 19125 } },
        });
        var study = Show(new("project", "Учебные материалы GOVFOR", "section=guide", Back: Role), new
        {
            section = "guide", page = 0, total = 24,
            items = new[] { new { id = "1", title = "Курс молодого бойца GOVFOR" },
                new { id = "2", title = "Военно-медицинская подготовка" }, new { id = "3", title = "Авиационная подготовка" },
                new { id = "4", title = "Подготовка оператора БПЛА" }, new { id = "5", title = "Тактическая подготовка" } },
        });
        return [
            ("Сервер", live), ("Статистика", Show(Week, Activity())), ("Карьера", Show(Role, Career())),
            ("Персонаж", character), ("Мой ахелп", Show(Ticket, Messages(42, "v3"))), ("Мои заявки", requests),
            ("Правила RuCM", Show(Rules, Books())), ("Апелляция", detail),
            ("Личные уведомления", NexusAlerts.Render(NexusAlerts.Settings(Home), Player, new NexusPreferences(Available: true))),
            ("Открытый профиль", publicProfile), ("Учебные материалы", study),
        ];
    }
}

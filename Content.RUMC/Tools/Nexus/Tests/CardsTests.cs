using System.Text.Json;
using Content.DiscordBot.Modules;
using Discord;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class CardsTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 17, 19, 20, 0, TimeSpan.FromHours(3));
    private static readonly Guid Player = Guid.NewGuid();

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static string Visible(Embed embed) => string.Join('\n',
        embed.Author?.Name, embed.Title, embed.Description,
        string.Join('\n', embed.Fields.Select(f => $"{f.Name} {f.Value}")), embed.Footer?.Text);

    private static void Valid(Embed embed)
    {
        Assert.That(embed.Length, Is.LessThanOrEqualTo(6000));
        Assert.That(embed.Title.Length, Is.InRange(1, 256));
        Assert.That(embed.Description?.Length ?? 0, Is.LessThanOrEqualTo(4096));
        Assert.That(embed.Fields.Length, Is.LessThanOrEqualTo(25));
        foreach (var field in embed.Fields)
        {
            Assert.That(field.Name.Length, Is.InRange(1, 256));
            Assert.That(field.Value.Length, Is.InRange(1, 1024));
        }
    }

    [Test]
    public void QueueDistinguishesOwnershipFromResponse()
    {
        var card = NexusCards.Build("tickets", "Активные обращения", Json(new
        {
            round = 5310, total = 22, filter = "active",
            counts = new { waiting = 6, open = 4, mine = 3, active = 22, closed = 10 },
            tickets = new object[]
            {
                new { id = 27, playerName = "Pilot", online = false, waiting = true, waitingSince = Time,
                    status = "Claimed", claimedByMe = true, answered = true, preview = "Шлюз снова сломался" },
                new { id = 26, playerName = "Rook", waiting = false, acknowledged = true, status = "Open", answered = false },
                new { id = 25, playerName = "Doc", waiting = true, acknowledged = true, status = "Claimed", claimedByName = "Fox" },
            },
        }), 2);
        Valid(card);
        Assert.That(card.Author?.Name, Does.Contain("5310"));
        Assert.That(card.Description, Does.Contain("**6**").And.Contain("**4**").And.Contain("**3**")
            .And.Contain("**22**").And.Contain("**10**"));
        Assert.That(card.Fields[0].Name, Does.Contain("Pilot").And.Contain("вне игры"));
        Assert.That(card.Fields[0].Value, Does.Contain("Снова ждёт").And.Contain("У тебя")
            .And.Contain("Шлюз снова").And.Contain($"<t:{Time.ToUnixTimeSeconds()}:t>"));
        Assert.That(card.Fields[1].Value, Does.Contain("Свободно").And.Contain("Приём подтверждён").And.Not.Contain("Ждёт"));
        Assert.That(card.Fields[2].Value, Does.Contain("Ждёт ответа").And.Contain("Fox").And.Contain("Приём подтверждён"));
    }

    [Test]
    public void EmptyWaitingFilterDoesNotImplyNoActiveTickets()
    {
        var card = NexusCards.Build("tickets", "Ждут ответа", Json(new
        {
            filter = "waiting", counts = new { waiting = 0, active = 3 }, total = 0, tickets = Array.Empty<object>(),
        }), 1);
        Assert.That(card.Description, Does.Contain("Активно **3**"));
        Assert.That(card.Fields.Single().Value, Does.Contain("никто не ждёт"));
    }

    [Test]
    public void StaffConversationShowsAudienceAndConnectionWithoutPromisingDelivery()
    {
        var data = Json(new
        {
            ticket = new { player = Player, playerName = "Pilot", id = 27, online = false, status = "Open", openedAt = Time },
            round = 42,
            history = new object[]
            {
                new { kind = "staff", authorName = "Fox", adminOnly = true, body = "Проверяю журнал", text = "[bold]old[/bold]", sentAt = Time.AddMinutes(2) },
                new { kind = "acknowledge", authorName = "Fox", body = "Видим обращение", sentAt = Time.AddMinutes(1) },
                new { kind = "player", authorName = "Pilot", body = "Нужна помощь", sentAt = Time },
                new { kind = "system", body = "Подключение", sentAt = Time.AddMinutes(-3) },
            },
        });
        var card = NexusCards.Build("tickets/history", "Обращение", data, 1);
        Valid(card);
        Assert.That(card.Description, Does.Contain("Вне игры").And.Contain("До смены раунда").And.Not.Contain("доставлен"));
        Assert.That(card.Fields[0].Name, Does.Contain("Только для админов").And.Contain("Fox"));
        Assert.That(card.Fields[0].Value, Does.Contain("Проверяю журнал").And.Not.Contain("old"));
        Assert.That(card.Fields[1].Name, Does.Contain("Приём подтверждён"));
        Assert.That(card.Fields[2].Name, Does.Contain("Игрок").And.Contain("Pilot"));
        Assert.That(card.Fields[3].Name, Does.Contain("Ранее в раунде"));
        var file = NexusCards.TranscriptExport(data, staff: true);
        Assert.That(file, Does.Contain("Раунд №42").And.Contain("16:20:00").And.Contain("UTC")
            .And.Contain("Проверяю журнал").And.Not.Contain("old"));
    }

    [Test]
    public void MetricsUseCurrentWaitCountAndDoNotRoundDownToWholeMinutes()
    {
        var card = NexusCards.Build("staff/ticket-metrics", "Сводка", Json(new
        {
            round = 5310, open = 4, opened = 16, closed = 12, waiting = 2, answered = 15,
            medianFirstResponseSeconds = 83,
        }), 1);
        Assert.That(card.Title, Does.Contain("5310"));
        Assert.That(card.Description, Does.Contain("Ждут ответа **2**"));
        Assert.That(card.Fields.Single().Value, Is.EqualTo("1 мин 23 с"));
    }

    [Test]
    public void PersonalHistoryAndExportOnlyUseVisibleText()
    {
        var data = Json(new
        {
            ticket = new { id = 123, status = "Closed", waiting = true, claimedByName = "Hidden", closedByName = "Hidden" },
            history = new object[]
            {
                new { authorName = "Hidden", body = "Hidden", text = "Ответ для игрока", fromMe = false },
                new { adminOnly = true, text = "Hidden" },
                new { staffOnly = true, text = "Hidden" },
            },
        });
        var card = NexusCards.Build("tickets/self", "Моё обращение", data, 1);
        Assert.That(Visible(card), Does.Contain("Ответ для игрока").And.Not.Contain("Hidden").And.Not.Contain("ждёт"));
        Assert.That(NexusCards.TranscriptExport(data), Does.Contain("Ответ для игрока").And.Not.Contain("Hidden"));
    }

    [Test]
    public void StaffProfileOnlyShowsCurrentCharacterWhileOnline()
    {
        JsonElement Profile(bool online) => Json(new
        {
            player = Player, account = "Mistral", online, currentCharacter = "Ева Коул", currentRole = "Пилот",
            discord = "123456789012345678", address = "192.0.2.1",
            characters = new[] { new { name = "Кай Мор", species = "Human", fullDescription = "Личная информация" } },
        });
        var visible = Visible(NexusCards.Build("staff/profile", "Игрок", Profile(true), 1));
        Assert.That(visible, Does.Contain("Mistral").And.Contain("Ева Коул").And.Contain("Пилот").And.Contain("Кай Мор"));
        Assert.That(visible, Does.Not.Contain(Player.ToString()).And.Not.Contain("192.0.2.1")
            .And.Not.Contain("123456789012345678").And.Not.Contain("Личная информация"));
        Assert.That(Visible(NexusCards.Build("staff/profile", "Игрок", Profile(false), 1)),
            Does.Not.Contain("Ева Коул").And.Not.Contain("Пилот"));
    }

    [Test]
    public void LogsKeepEventIdentifiersInDetailsAndExport()
    {
        var message = $"{Player} " + new string('л', 1200) + " конец";
        var row = Json(new { id = 712, typeName = "Damaged", impact = 2, date = Time, message });
        var data = Json(new { round = 5310, records = new[] { row } });
        var list = NexusCards.Build("staff/logs", "Игровой журнал", data, 1);
        var detail = NexusCards.Detail("staff/logs", data, row);
        Valid(detail);
        Assert.That(list.Fields.Single().Value, Does.EndWith("…"));
        Assert.That(Visible(detail), Does.Contain("№712").And.Contain("5310").And.Contain("Критическая").And.Contain("конец"));
        Assert.That(NexusCards.LogExport(data), Does.Contain("№712").And.Contain("5310").And.Contain(message));
    }

    [Test]
    public void NoteKeepsOriginalRoundEditorVisibilityAndTime()
    {
        var row = Json(new
        {
            id = 7, kind = "Note", author = "Doc", editor = "Fox", message = "Первый абзац\nВторой абзац",
            createdAt = Time, lastEditedAt = Time.AddMinutes(3), secret = true, severity = "High", rounds = new[] { 105, 110 },
        });
        var card = NexusCards.Detail("staff/notes", Json(new { account = "Pilot" }), row);
        Valid(card);
        Assert.That(Visible(card), Does.Contain("Pilot").And.Contain("Doc").And.Contain("Fox")
            .And.Contain("№105").And.Contain("№110").And.Contain("Только для админов").And.Contain("Высокая"));
        Assert.That(card.Description, Does.Contain("абзац\nВторой"));
    }

    [Test]
    public void RevokedPenaltyDoesNotAdvertiseActivePerpetualBan()
    {
        var row = Json(new { id = 22, kind = "Role", active = true, revoked = true, roles = new[] { "CMJobRifleman" }, reason = "Причина" });
        var card = NexusCards.Detail("penalties/self", Json(new { account = "Restricted" }), row);
        Assert.That(Visible(card), Does.Contain("Снято").And.Contain("Стрелок").And.Not.Contain("Restricted")
            .And.Not.Contain("бессрочно").And.Not.Contain("CMJobRifleman"));
    }

    [Test]
    public void TwoThousandEscapedCharactersFitAllDetails()
    {
        var longText = new string('*', 2000);
        var row = Json(new
        {
            id = 1337, message = longText, reason = longText, roles = Enumerable.Repeat(new string('щ', 90), 40),
            roundIds = new[] { 1, 2 }, banTime = Time, typeName = "Chat", impact = 1, kind = "Role",
        });
        var data = Json(new { account = "Pilot", round = 111 });
        foreach (var route in new[] { "staff/notes", "staff/logs", "staff/penalties", "penalties/self" })
        {
            var detail = NexusCards.Detail(route, data, row);
            Valid(detail);
            Assert.That(detail.Description.Count(c => c == '*'), Is.EqualTo(2000));
            Assert.That(detail.Description, Does.Not.EndWith("…"));
        }
    }

    [Test]
    public void UntrustedTextCannotCreateMentionsOrBrokenSurrogates()
    {
        var name = "@everyone <@123> \u202e[abc](test)" + string.Concat(Enumerable.Repeat("😀", 200));
        var data = Json(new { roles = Enumerable.Repeat(new { name, id = "InternalRoleId", whitelisted = true }, 5) });
        var card = NexusCards.Build("staff/roles", "Ограничение", data, 1);
        Valid(card);
        var text = Visible(card);
        foreach (var token in new[] { "@", "\u202e", "[abc]", "InternalRoleId" })
            Assert.That(text.Contains(token, StringComparison.Ordinal), Is.False);
        Assert.That(text, Does.Not.Contain("нужен допуск"));
        Assert.DoesNotThrow(() => new System.Text.UTF8Encoding(false, true).GetBytes(text));
    }
}

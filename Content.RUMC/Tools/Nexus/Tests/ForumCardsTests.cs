using System.Globalization;
using System.Text;
using System.Text.Json;
using Content.DiscordBot;
using Content.DiscordBot.Modules;
using Discord;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class ForumCardsTests
{
    private const string Marker = "nx.7ztQnXgzGjhW2ra3";
    private static readonly DateTimeOffset Time = new(2026, 12, 17, 19, 20, 0, TimeSpan.FromHours(3));
    private static readonly NexusForumEvent First = new(Guid.NewGuid().ToString("N"), Guid.NewGuid(), 5310, 42,
        Guid.NewGuid(), "Mistral", Time, "player", "Mistral",
        "После посадки не открывается шлюз в ангаре. Можете проверить?", "Open", null, true, false, "opaque-version");

    private static string Visible(NexusForumPost post) => string.Join('\n', post.Card.Author?.Name,
        post.Card.Title, post.Card.Description, post.Card.Footer?.Text,
        string.Join('\n', post.Card.Fields.Select(f => $"{f.Name} {f.Value}")));

    private static string[] Actions(NexusForumPost post) =>
        post.Controls?.Components.SelectMany(row => row.Components).OfType<ButtonComponent>()
            .Select(button => button.CustomId).ToArray() ?? [];

    private static void Valid(NexusForumPost post)
    {
        Assert.That(post.Card.Length, Is.LessThanOrEqualTo(6000));
        Assert.That(post.Card.Author?.Name.Length, Is.InRange(1, 256));
        Assert.That(post.Card.Description?.Length, Is.InRange(1, 4096));
        Assert.That(post.Card.Footer?.Text.Length, Is.InRange(1, 2048));
        if (post.Controls == null)
            return;
        Assert.That(post.Controls.Components.Count, Is.InRange(1, 5));
        foreach (var row in post.Controls.Components)
            Assert.That(row.Components.Count, Is.InRange(1, 3));
        var ids = Actions(post);
        Assert.That(ids, Is.Unique);
        foreach (var id in ids)
            Assert.That(id, Does.Match("^nxfm:(reply|comment|open|player|claim|acknowledge|assign|release|close|reopen|logs|notes|penalties)$"));
    }

    [Test]
    public void LobbyTransitionExplainsWhyTheThreadChangedRound()
    {
        var opening = First with { Round = 0, Kind = "status", Waiting = false, Text = null, AuthorName = null };
        Assert.That(NexusForumCards.Title(opening), Does.Contain("Лобби"));
        Assert.That(NexusForumCards.Title(opening), Is.EqualTo(NexusForumCards.Title(First with { Round = 0 })));
        var move = opening with { Round = First.Round, PreviousRound = 0, Waiting = true };
        Assert.That(NexusForumCards.Opening(move), Is.False);
        var post = NexusForumCards.Messages(move, Marker).Single();
        Assert.That(post.Card.Description, Does.Contain("из лобби").And.Contain("5310"));
        Assert.That(post.Card.Footer?.Text, Does.StartWith("Ждёт ответа"));
    }

    // CMU14 method
    [Test]
    public void OnlyTheStarterChangesWithTicketState()
    {
        var free = NexusForumCards.Header(First, Marker);
        Valid(free);
        Assert.That(free.Card.Footer?.Text, Does.StartWith("Обновлено").And.EndWith(" · " + Marker));
        Assert.That(free.Card.Timestamp, Is.EqualTo(First.Timestamp));
        Assert.That(Visible(free), Does.Contain("Mistral").And.Contain("Ждёт ответа").And.Contain("Никто не взял"));
        Assert.That(Visible(free), Does.Contain("Ответить").And.Contain("подтверждение приёма")
            .And.Contain("причину закрытия").And.Contain("остаются в Discord"));
        Assert.That(Actions(free), Is.EquivalentTo(new[] { "nxfm:claim", "nxfm:acknowledge", "nxfm:reply", "nxfm:comment",
            "nxfm:assign", "nxfm:open", "nxfm:player", "nxfm:logs", "nxfm:notes", "nxfm:penalties" }));
        Assert.That(Actions(NexusForumCards.Header(First with { Acknowledged = true }, Marker)),
            Does.Not.Contain("nxfm:acknowledge"));
        Assert.That(Actions(NexusForumCards.Header(First with { Answered = true }, Marker)),
            Does.Not.Contain("nxfm:acknowledge"));

        var taken = First with { Status = "Claimed", ClaimedBy = "Fox", Acknowledged = true };
        var active = NexusForumCards.Header(taken, Marker);
        Assert.That(NexusForumCards.Title(taken with { Waiting = false }), Is.EqualTo(NexusForumCards.Title(taken)));
        Valid(active);
        Assert.That(Visible(active), Does.Contain("Ждёт ответа").And.Contain("Fox").And.Contain("Приём подтверждён"));
        Assert.That(Actions(active), Does.Contain("nxfm:release").And.Contain("nxfm:assign").And.Contain("nxfm:close"));
        Assert.That(Actions(active), Does.Not.Contain("nxfm:claim").And.Not.Contain("nxfm:acknowledge"));
        var resolved = taken with { Status = "Closed" };
        var closed = NexusForumCards.Header(resolved, Marker);
        Valid(closed);
        Assert.That(Visible(closed), Does.Contain("Закрыто").And.Not.Contain("Ждёт ответа"));
        Assert.That(Actions(closed), Is.EquivalentTo(new[] { "nxfm:reopen", "nxfm:open", "nxfm:player",
            "nxfm:logs", "nxfm:notes", "nxfm:penalties" }));
        var prefix = NexusForumCards.Prefix(First);
        Assert.That(prefix, Does.Contain("42").And.Contain("5310"));
        var title = NexusForumCards.Title(First);
        Assert.That(title, Is.EqualTo(prefix + First.PlayerName));
        Assert.That(NexusForumCards.Title(taken), Is.EqualTo(title));
        Assert.That(NexusForumCards.Title(taken with { ClaimedBy = "Delta", Waiting = false }), Is.EqualTo(title));
        Assert.That(NexusForumCards.Title(resolved), Is.EqualTo(title));
        var plain = First with { PlayerName = "Echo_1.2" };
        Assert.That(NexusForumCards.Title(plain), Does.EndWith(plain.PlayerName));
    }

    [TestCase("Open", null, "Игрок ждёт ответа")]
    [TestCase("Claimed", "Fox", "Ответственный — Fox")]
    [TestCase("Closed", null, "Причина закрытия не указана")]
    public void EmptyStatusHasAnExplanation(string status, string? owner, string expected)
    {
        var line = First with { Status = status, Kind = "status", ClaimedBy = owner, AuthorName = null, Text = null };
        var post = NexusForumCards.Messages(line, Marker).Single();
        Valid(post);
        Assert.That(post.Card.Description, Does.Contain(expected));
        Assert.That(post.Card.Footer?.Text, Does.EndWith(" · " + Marker + ".0"));
    }

    [TestCase(null)]
    [TestCase("Передаю вопрос следующей смене.")]
    public void ReopenedAndReleasedTicketsReturnToTheQueue(string? text)
    {
        var line = First with { Kind = "status", AuthorName = "Fox", Text = text };
        var returned = NexusForumCards.Messages(line, Marker).Single();
        Assert.That(returned.Card.Author?.Name, Does.Contain("Возвращено в очередь").And.Contain("Fox"));
        Assert.That(returned.Card.Footer?.Text, Does.StartWith("Можно взять в работу").And.EndWith(" · " + Marker + ".0"));
        if (text != null)
            Assert.That(returned.Card.Description, Is.EqualTo(Format.Sanitize(text)));
        var initial = NexusForumCards.Messages(line with { AuthorName = null, Text = null }, Marker).Single();
        Assert.That(initial.Card.Author?.Name, Is.EqualTo("В очереди"));
    }

    [TestCase("player", "Ждёт ответа")]
    [TestCase("staff", "Ответ доступен игроку")]
    [TestCase("comment", "Видно только сотрудникам")]
    [TestCase("acknowledge", "Игрок всё ещё ждёт ответа")]
    [TestCase("system", "Событие игрового сервера")]
    public void FootersExplainAudienceOrStateBeforeTheTransportMarker(string kind, string hint)
    {
        var line = First with { Kind = kind, Status = "Claimed", ClaimedBy = "Fox", Waiting = kind != "staff" };
        var message = NexusForumCards.Messages(line, Marker).Single();
        Assert.That(message.Card.Footer?.Text, Does.StartWith(hint).And.EndWith(" · " + Marker + ".0"));
    }

    [Test]
    public void PrivateCommentsAndPublicRepliesAreDistinct()
    {
        var reply = First with { Kind = "staff", Status = "Claimed", ClaimedBy = "Fox", AuthorName = "Fox",
            Waiting = false, Text = "Попробуй открыть шлюз изнутри." };
        var note = NexusForumCards.Messages(reply with { Kind = "comment" }, Marker).Single();
        var publicPost = NexusForumCards.Messages(reply, Marker).Single();
        Assert.That(note.Card.Author?.Name, Does.Contain("Только для админов").And.Contain("Fox"));
        Assert.That(publicPost.Card.Author?.Name, Does.Contain("Ответ игроку").And.Contain("Fox"));
        Assert.That(note.Card.Color, Is.Not.EqualTo(publicPost.Card.Color));
        Assert.That(Actions(note), Does.Contain("nxfm:comment").And.Not.Contain("nxfm:reply"));
        Assert.That(Actions(publicPost), Does.Contain("nxfm:reply").And.Contain("nxfm:close"));
        var closed = NexusForumCards.Messages(reply with { Kind = "status", Status = "Closed",
            Text = "Шлюз работает, игрок подтвердил." }, Marker).Single();
        Assert.That(closed.Card.Author?.Name, Does.Contain("закрыто"));
        Assert.That(closed.Card.Footer?.Text, Does.StartWith("Игрок видит причину закрытия").And.EndWith(" · " + Marker + ".0"));
        Assert.That(closed.Card.Description, Is.EqualTo(Format.Sanitize("Шлюз работает, игрок подтвердил.")));
        Assert.That(Actions(closed), Does.Contain("nxfm:reopen").And.Not.Contain("nxfm:reply"));
        var system = NexusForumCards.Messages(reply with { Kind = "system", AuthorName = null,
            Text = "Игрок покинул сервер." }, Marker).Single();
        Assert.That(system.Card.Description, Is.EqualTo(Format.Sanitize("Игрок покинул сервер.")));
        Assert.That(system.Controls, Is.Null);
    }

    [Test]
    public void LongMessagesKeepWordsEmojiAndPartMarkers()
    {
        var body = new string('Ё', 4095) + "👨‍🔧" + string.Concat(Enumerable.Repeat("Шлюз закрыт. \n", 600)) +
                   new string('я', 4200) + "Конец";
        var parts = NexusForumCards.Messages(First with { Text = body }, Marker);
        Assert.That(parts.Count, Is.GreaterThan(2));
        Assert.That(string.Concat(parts.Select(p => p.Card.Description)), Is.EqualTo(Format.Sanitize(body)));
        Assert.That(parts[1].Card.Description, Does.StartWith("👨‍🔧"));
        for (var index = 0; index < parts.Count; index++)
        {
            var post = parts[index];
            Valid(post);
            Assert.That(post.Card.Footer?.Text, Does.StartWith("Ждёт ответа").And.EndWith(" · " + Marker + "." + index.ToString(CultureInfo.InvariantCulture)));
            Assert.That(post.Card.Author?.Name, Does.Contain($"{index + 1}/{parts.Count}"));
            Assert.That(post.Card.Timestamp, Is.EqualTo(First.Timestamp));
            Assert.DoesNotThrow(() => new UTF8Encoding(false, true).GetBytes(post.Card.Description!));
            if (index < parts.Count - 1)
                Assert.That(post.Controls, Is.Null);
        }
        Assert.That(Actions(parts[^1]), Does.Contain("nxfm:reply"));
    }

    [Test]
    public void RoutingDataAndCredentialsAreRedactedBeforeWrapping()
    {
        var hostile = First with
        {
            PlayerName = $"@everyone <@123> \u202e{First.Player:D}" + string.Concat(Enumerable.Repeat("🚀", 64)),
            AuthorName = $"@here {First.Instance:N}",
            ClaimedBy = First.Cursor, Status = "Claimed", Kind = "comment",
            Text = new string('Я', 4070) + $" {First.Cursor} {First.Player:D} {First.Instance:N} {First.Version}\n" +
                "https://discord.com/api/webhooks/123456789/fictional_secret\nAuthorization: Bearer fictional_secret\n" +
                "@everyone <@&123> #канал \u202e\n# Заголовок\n[ссылка](https://example.invalid/)",
        };
        var title = NexusForumCards.Title(hostile);
        Assert.That(title.Length, Is.InRange(1, 100));
        Assert.DoesNotThrow(() => new UTF8Encoding(false, true).GetBytes(title));
        var posts = NexusForumCards.Messages(hostile, Marker).Prepend(NexusForumCards.Header(hostile, Marker)).ToArray();
        foreach (var post in posts)
            Valid(post);
        // Check the actual code points. Culture-sensitive substring matching treats U+202E as empty.
        var visible = title + string.Concat(posts.Select(Visible));
        foreach (var hidden in new[] { First.Cursor, First.Version, First.Player.ToString("D"), First.Instance.ToString("N"),
                     "fictional", "webhooks", "@", "\u202e", "[ссылка]", "\n# Заголовок" })
            Assert.That(visible.Contains(hidden, StringComparison.Ordinal), Is.False);
        Assert.That(visible, Does.Contain("‹скрыто›"));
    }

    internal static IEnumerable<(string, NexusForumPost)> Samples()
    {
        var accepted = First with { Kind = "acknowledge", AuthorName = "Fox", Status = "Claimed", ClaimedBy = "Fox",
            Acknowledged = true, Timestamp = Time.AddSeconds(12), Text = "Администрация приняла обращение." };
        var note = accepted with { Kind = "comment", Timestamp = Time.AddSeconds(34),
            Text = "Проверяю питание ангара. Соседний шлюз работает." };
        var reply = note with { Kind = "staff", Waiting = false, Timestamp = Time.AddMinutes(1),
            Text = "Питание восстановлено. Попробуй открыть шлюз изнутри и напиши, получилось ли." };
        var latest = reply with { Kind = "player", AuthorName = First.PlayerName, Waiting = true,
            Timestamp = Time.AddSeconds(95), Text = "Внутренний открылся, а внешний всё ещё не реагирует." };
        yield return ("Ахелп №42 · Ждёт ответа", NexusForumCards.Header(latest, "nx.header.0042"));
        var events = new[] { ("Игрок", First), ("Подтверждение приёма", accepted), ("Только для админов", note),
            ("Ответ игроку", reply), ("Повторный вопрос", latest) };
        for (var i = 0; i < events.Length; i++)
            yield return (events[i].Item1, NexusForumCards.Messages(events[i].Item2, $"nx.event.0042.{i}").Single());
    }

    [Test]
    public void PreviewForum()
    {
        var samples = Samples().ToArray();
        foreach (var (_, post) in samples)
            Valid(post);
        var preview = samples.Select(sample => new
        {
            name = sample.Item1, author = sample.Item2.Card.Author?.Name, title = sample.Item2.Card.Title,
            description = sample.Item2.Card.Description, timestamp = sample.Item2.Card.Timestamp,
            fields = sample.Item2.Card.Fields.Select(f => new { name = f.Name, value = f.Value }),
            footer = sample.Item2.Card.Footer?.Text, color = $"#{sample.Item2.Card.Color?.RawValue:X6}",
            rows = sample.Item2.Controls?.Components.Select(row => row.Components.OfType<ButtonComponent>()
                .Select(button => new { label = button.Label, style = button.Style.ToString(), options = Array.Empty<string>() }))
                .ToArray() ?? [],
        });
        File.WriteAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "nexus-forum-preview.json"),
            JsonSerializer.Serialize(preview));
    }
}

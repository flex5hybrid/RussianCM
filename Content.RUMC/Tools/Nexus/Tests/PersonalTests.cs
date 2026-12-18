using System.Text.Json;
using Content.DiscordBot;
using Content.DiscordBot.Modules;
using Discord;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class PersonalTests
{
    private static readonly NexusAccess Player = new(false, false, false, false, false, false);

    private static NexusPanel Render(NexusView view, int timers = 53, int people = 51)
    {
        var payload = JsonSerializer.SerializeToElement(new
        {
            account = "Mistral", linked = true, overallSeconds = 180000, totalTrackers = timers,
            trackers = Enumerable.Range(0, timers).Skip(25 * view.Page).Take(25)
                .Select(i => new { id = i == 0 ? "Overall" : $"Job{i}", name = $"Роль {i}", seconds = 10000 - i }),
            characters = Enumerable.Range(1, people).Select(i => new { name = $"Персонаж {i}", species = "Human" }),
        });
        return NexusWorkspace.Render(view, payload, Player, "");
    }

    [Test]
    public void ProfileShowsPrivateSubscriptionSummaryOnlyWhenAvailable()
    {
        var payload = JsonSerializer.SerializeToElement(new { account = "Marine", linked = true });
        NexusPanel Home(NexusPreferences prefs) =>
            NexusWorkspace.Render(NexusView.Profile, payload, Player, "", prefs);
        var active = Home(new(true, true, "Pilot", Watch: new(true, "Luna", "Луна"), WatchKey: "secret-key"));
        var summary = active.Card.Fields.Single(field => field.Name == "Личные уведомления").Value;
        Assert.That(summary, Does.Contain("Обращения").And.Contain("Допуск").And.Contain("Луна")
            .And.Contain("Начало каждого раунда").And.Not.Contain("secret-key"));
        Assert.That(Button(active, "Уведомления")?.Route, Is.EqualTo("alerts"));
        Assert.That(Home(new(true)).Card.Fields.Last().Value, Does.Contain("выключены"));
        Assert.That(Home(new()).Card.Fields.Any(field => field.Name == "Личные уведомления"), Is.False);
    }

    private static NexusView? Button(NexusPanel panel, string label)
    {
        return PanelTests.Find(panel, label)?.View;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OpenAndReadAllPages(bool characters)
    {
        var profile = Render(NexusView.Profile);
        Assert.That(profile.Card.Fields[0].Value.Split('\n'), Has.Length.EqualTo(3));
        Assert.That(profile.Card.Fields[1].Value.Split('\n'), Has.Length.EqualTo(2));
        var view = Button(profile, characters ? "Персонажи" : "Время по ролям");
        var seen = new List<string>();
        var pages = 0;
        while (view != null)
        {
            Assert.That(++pages, Is.LessThanOrEqualTo(11));
            if (characters)
                Assert.That(view.Path, Is.EqualTo("profile/self"));
            var panel = Render(view);
            var lines = panel.Card.Fields.Single().Value.Split('\n');
            Assert.That(lines.Length, Is.InRange(1, 5));
            Assert.That(panel.Card.Description, Does.Contain("50 ч"));
            Assert.That(Button(panel, "К профилю"), Is.EqualTo(NexusView.Profile));
            Assert.That(Button(panel, "Допуск к ролям")?.Back, Is.EqualTo(view));
            seen.AddRange(lines.Select(line => line.Split(" · ")[0]));
            view = Button(panel, "Далее →");
        }

        var label = characters ? "Персонаж" : "Роль";
        Assert.That(seen, Is.EqualTo(Enumerable.Range(1, characters ? 51 : 52).Select(i => $"{label} {i}")));
    }

    [Test]
    public void BackCrossesTheShortLastSliceOfTheFirstPage()
    {
        var view = NexusView.Profile with { Details = true, Page = 1 };
        var first = Render(view);
        Assert.That(first.Card.Fields.Single().Value, Does.StartWith("Роль 25 ·"));
        var previous = Button(first, "← Назад")!;
        Assert.That(previous.Path, Is.EqualTo("profile/self"));
        var last = Render(previous);
        var lines = last.Card.Fields.Single().Value.Split('\n');
        Assert.That(lines, Has.Length.EqualTo(4));
        Assert.That(lines[^1], Does.StartWith("Роль 24 ·"));
        Assert.That(Button(last, "Далее →"), Is.EqualTo(view));
        var people = Button(first, "Персонажи")!;
        Assert.That(people.Path, Is.EqualTo("profile/self"));
        Assert.That(Render(people).Card.Fields.Single().Value, Does.StartWith("Персонаж 1 · Человек"));
    }

    [Test]
    public void EmptyAndSmallProfilesHaveNoRedundantNavigation()
    {
        foreach (var panel in new[] { Render(NexusView.Profile, 0, 0), Render(NexusView.Profile, 4, 2) })
        {
            Assert.That(Button(panel, "Время по ролям"), Is.Null);
            Assert.That(Button(panel, "Персонажи"), Is.Null);
            Assert.That(Button(panel, "Допуск к ролям"), Is.Not.Null);
            Assert.That(Button(panel, "Мои раунды"), Is.Not.Null);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void LongNamesStayReadableAndWithinLimits(bool characters)
    {
        var name = string.Concat(Enumerable.Repeat("💡_**", 200));
        var data = JsonSerializer.SerializeToElement(new
        {
            account = name, totalTrackers = 25,
            trackers = Enumerable.Repeat(new { id = "Job", name, seconds = long.MaxValue }, 25),
            characters = Enumerable.Repeat(new { name, species = name }, 50),
        });
        var panel = NexusWorkspace.Render(NexusView.Profile with { Characters = characters, Details = !characters },
            data, Player, "");
        var field = panel.Card.Fields.Single().Value;
        Assert.That(field.Length, Is.LessThanOrEqualTo(1024));
        Assert.That(field.Split('\n'), Has.Length.EqualTo(5));
        Assert.That(field, Does.Not.Contain("�"));
        Assert.That(panel.Card.Length, Is.LessThan(6000));
    }

    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly NexusView StaffView = new("staff/profile", "Профиль игрока", $"player={AccountId:D}",
        Player: AccountId, Account: "Orion", Instance: Guid.NewGuid(), ActorKey: "test-key");

    private static NexusPanel Staff(NexusView view, bool logs = true, int total = 27)
    {
        var offset = view.Page * 25;
        var payload = JsonSerializer.SerializeToElement(new
        {
            player = AccountId, account = "Orion", overallSeconds = 600, totalTrackers = total,
            trackers = Enumerable.Range(1, total).Skip(offset).Take(25)
                .Select(i => new { id = "Job", name = $"Роль {i}", seconds = 1000 - i }),
            characters = Enumerable.Range(1, total).Select(i => new { name = $"Игрок {i}", species = "Human" }),
            rounds = Enumerable.Range(1, total).Skip(offset).Take(25)
                .Select(i => new { round = 6000 - i, preset = "Insurgency", winner = "Govfor" }),
            hasMoreRounds = offset + 25 < total,
        });
        return NexusWorkspace.Render(view, payload, Player with { Profiles = true, Logs = logs },
            "https://cdn.discordapp.com/embed/avatars/0.png");
    }

    [TestCase("Время по ролям")]
    [TestCase("Персонажи")]
    public void StaffDetailsReturnToSamePlayerAndPage(string label)
    {
        var summary = StaffView with { Page = 1 };
        var detail = Button(Staff(summary), label)!;
        var panel = Staff(detail);
        Assert.That(panel.Card.Author?.Name, Does.Contain("Служебный профиль"));
        Assert.That(panel.Card.Thumbnail, Is.Null);
        Assert.That(panel.Card.Title, Is.EqualTo("Orion"));
        Assert.That(Button(panel, "К профилю"), Is.EqualTo(summary));
        Assert.That(panel.Card.Fields.Single().Value, Does.StartWith(label == "Персонажи" ? "Игрок 1 ·" : "Роль 26 ·"));
        Assert.Throws<NexusNotice>(() => Staff(detail with { Player = Guid.NewGuid() }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void StaffHistoryPagesAndLogAccess(bool logs)
    {
        var view = Button(Staff(StaffView, logs), "История раундов")!;
        for (var i = 0; i < 6; i++)
        {
            var panel = Staff(view, logs);
            var expected = i == 5 ? 2 : 5;
            Assert.That(panel.Card.Author?.Name, Does.Contain("Служебный профиль"));
            Assert.That(panel.Card.Fields.Length, Is.EqualTo(expected));
            Assert.That(panel.Card.Fields[0].Name, Does.StartWith($"№{5999 - 5 * i} ·"));
            Assert.That(Button(panel, "К профилю"), Is.EqualTo(StaffView));
            var events = panel.Options.Values.Where(item => item.View.Route == "staff/logs").ToArray();
            Assert.That(events.Length, Is.EqualTo(logs ? expected : 0));
            if (logs)
            {
                var selected = events[0].View;
                Assert.That(selected.Query, Is.EqualTo($"player={AccountId:D}&round={5999 - 5 * i}"));
                Assert.That(selected.Back, Is.EqualTo(view));
                Assert.That(selected.Instance, Is.EqualTo(StaffView.Instance));
                Assert.That(selected.ActorKey, Is.EqualTo(StaffView.ActorKey));
            }

            if (i == 5)
            {
                Assert.That(Button(panel, "Старее →"), Is.Null);
                var previous = Button(panel, "← Новее")!;
                Assert.That(previous.Page, Is.Zero);
                Assert.That(previous.Slice, Is.EqualTo(4));
            }
            else
                view = Button(panel, "Старее →")!;
        }
    }

    [Test]
    public void EmptySectionsAndKnownLastPageHaveNoDeadButtons()
    {
        var empty = Staff(StaffView, total: 0);
        foreach (var label in new[] { "История раундов", "Персонажи", "Время по ролям" })
            Assert.That(Button(empty, label), Is.Null);
        var history = StaffView with { RoundHistory = true, Slice = 4, Back = StaffView };
        Assert.That(Button(Staff(history, total: 25), "Старее →"), Is.Null);
    }
}

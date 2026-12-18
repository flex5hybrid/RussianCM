using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Content.Server.Administration;
using Content.Server.Database;
using Content.Server.Players.PlayTimeTracking;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusPortalTest
{
    [Test]
    public async Task ActivityUsesMoscowMidnightAndDistinguishesUnknownDaysFromInactivity()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var first = new DateOnly(2026, 12, 16);
            var midnight = new DateTime(2026, 12, 17, 21, 0, 2, DateTimeKind.Utc);
            var player = Guid.NewGuid();
            var days = new Dictionary<int, long>();
            PlayTimeTrackingManager.SplitNexusTime(days, midnight, TimeSpan.FromSeconds(5));
            await PlayTimeTrackingManager.AppendNexusTime(dir.FullName, [(player, days), (Guid.NewGuid(), days)]);
            await PlayTimeTrackingManager.AppendNexusTime(dir.FullName, [(player, days)]);
            var saved = await PlayTimeTrackingManager.ReadNexusTime(dir.FullName, player, first.DayNumber,
                first.DayNumber + 2, CancellationToken.None);
            var rows = JsonSerializer.SerializeToElement(ServerApi.NexusTimeline(first, 3,
                [midnight, midnight.AddSeconds(-3), midnight], saved));
            Assert.That(rows[0].GetProperty("seconds").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(rows[1].GetProperty("seconds").GetInt64(), Is.EqualTo(6));
            Assert.That(rows[2].GetProperty("seconds").GetInt64(), Is.EqualTo(4));
            Assert.That(rows[1].GetProperty("rounds").GetInt32(), Is.EqualTo(1));
            Assert.That(rows[2].GetProperty("rounds").GetInt32(), Is.EqualTo(2));
            var other = await PlayTimeTrackingManager.ReadNexusTime(dir.FullName, Guid.NewGuid(), first.DayNumber,
                first.DayNumber + 2, CancellationToken.None);
            Assert.That(other.Values, Is.EqualTo(new long[] { 0, 0 }));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Test]
    public async Task PortalUsesMountedRulesTrainingChangelogCatalogAndCharacterLayers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var api = server.ResolveDependency<ServerApi>();
        await server.WaitAssertion(() =>
        {
            var index = api.NexusProjectIndex();
            foreach (var section in new[] { "rules", "guide", "news" })
                Assert.That(index.Any(item => item.Section == section && item.Text.Length > 0), Is.True, section);
            Assert.That(index.All(e => ServerApi.NexusArticlePages(e.Text).All(page => page.Length <= 1400)), Is.True);
            var firstRule = index.First(e => e.Section == "rules");
            Assert.That(firstRule.Related, Does.Contain("RuMCRule01.xml"));
            Assert.That(index.Any(e => e.Section == "guide" && e.Id.Contains("InstructorHandbook")), Is.False);
            var clean = ServerApi.NexusGuideText("<Document># Правила\n[textlink=\"Связь\" link=\"Ping\"] &amp; <!--hidden--> устав</Document>");
            Assert.That(clean, Is.EqualTo("Правила\nСвязь &  устав"));
            var career = JsonSerializer.SerializeToElement(api.NexusCareer(new Dictionary<string, TimeSpan>(), new HashSet<string>()));
            Assert.That(career.GetProperty("pendingCount").GetInt32() + career.GetProperty("readyCount").GetInt32() +
                career.GetProperty("reviewCount").GetInt32(), Is.Positive);
            var look = api.NexusAppearance(new Profile
            {
                Species = "Human", CharacterName = "Тест", Sex = "Male", HairName = "HumanHairAfro",
                SkinColor = "#E2A178", EyeColor = "#339999", HairColor = "#613837", FacialHairColor = "#613837",
            });
            Assert.That(look.Layers.Count, Is.GreaterThanOrEqualTo(4));
            var portrait = api.NexusPortrait(look.Layers);
            Assert.That(portrait, Is.Not.Null, string.Join(", ", look.Layers.Select(l => l.Path)));
            var png = Convert.FromBase64String(portrait!);
            Assert.That(png.Take(4), Is.EqualTo(new byte[] { 137, 80, 78, 71 }));
            File.WriteAllBytes(Path.Combine(TestContext.CurrentContext.WorkDirectory, "nexus-sample.png"), png);
        });
        await pair.CleanReturnAsync();
    }
}

using System.Linq;
using System.Text.Json;
using System.Threading;
using Content.Server.Administration;
using Content.Server.Database;
using Content.Shared._RuCM.Kaban;
using Content.Shared.Players.PlayTimeTracking;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusProfileTest
{
    [Test]
    public async Task MenuUsesVisibleRolesWithLiveTimeRequirementsAndProfilesPageByDuration()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var api = server.ResolveDependency<ServerApi>();
        var times = Enumerable.Range(1, 25).Reverse().Select(i => new PlayTime
        {
            Tracker = $"Legacy{i:00}", TimeSpent = TimeSpan.FromMinutes(10),
        }).ToList();
        Assert.That(ServerApi.NexusOverallSeconds(times), Is.Null);
        times.Add(new PlayTime { Tracker = PlayTimeTrackingShared.TrackerOverall.Id, TimeSpent = TimeSpan.FromHours(20) });
        Assert.That(ServerApi.NexusOverallSeconds(times), Is.EqualTo(72000));

        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var roles = server.System<SharedRoleSystem>();
            var expected = KabanJobCatalog.Jobs(prototypes)
                .Where(job => roles.GetRoleRequirements(job)?.Any(requirement =>
                    requirement is OverallPlaytimeRequirement or RoleTimeRequirement or DepartmentTimeRequirement) == true)
                .ToDictionary(job => job.ID);
            Assert.That(expected, Is.Not.Empty);
            var ids = new HashSet<string>();
            for (var offset = 0; offset < expected.Count; offset += 25)
            {
                var menu = JsonSerializer.SerializeToElement(api.NexusRolePage(offset));
                Assert.That(menu.GetProperty("total").GetInt32(), Is.EqualTo(expected.Count));
                var page = menu.GetProperty("roles").EnumerateArray().ToArray();
                Assert.That(page.Length, Is.EqualTo(Math.Min(25, expected.Count - offset)));
                foreach (var choice in page)
                {
                    var id = choice.GetProperty("id").GetString()!;
                    Assert.That(ids.Add(id), Is.True);
                    var job = expected[id];
                    Assert.That(job.Hidden || job.Abstract || !job.SetPreference, Is.False);
                    var progress = JsonSerializer.SerializeToElement(api.NexusRoleProgress(id, new Dictionary<string, TimeSpan>()));
                    Assert.That(progress.GetProperty("role").GetString(), Is.EqualTo(choice.GetProperty("name").GetString()));
                    Assert.That(progress.GetProperty("requirements").GetArrayLength(), Is.Positive);
                }
            }

            var sample = expected.Values.First(job => prototypes.Index(job.PlayTimeTracker).ShowInStatsMenu);
            var allJobs = KabanJobCatalog.Jobs(prototypes);
            var staffRoles = JsonSerializer.SerializeToElement(api.NexusRolePage(0, true));
            Assert.That(staffRoles.GetProperty("total").GetInt32(), Is.EqualTo(allJobs.Length));
            var matching = JsonSerializer.SerializeToElement(api.NexusRolePage(0, true, sample.ID.ToUpperInvariant()));
            Assert.That(matching.GetProperty("roles").EnumerateArray().Any(item => item.GetProperty("id").GetString() == sample.ID),
                Is.True);
            var nothing = JsonSerializer.SerializeToElement(api.NexusRolePage(0, false, "NoSuchNexusRole"));
            Assert.That(nothing.GetProperty("total").GetInt32(), Is.Zero);
            times.Add(new PlayTime { Tracker = sample.PlayTimeTracker.Id, TimeSpent = TimeSpan.FromHours(2) });
            Assert.That(api.NexusRoleProgress("NoSuchNexusRole", new Dictionary<string, TimeSpan>()), Is.Null);
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        foreach (var staff in new[] { false, true })
        {
            var first = api.NexusTrackerPageAsync(times, 0, staff);
            var second = api.NexusTrackerPageAsync(times, 25, staff);
            while (!first.IsCompleted || !second.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                await pair.RunTicksSync(1);
            }

            Assert.That((await first).Total, Is.EqualTo(27));
            Assert.That((await second).Total, Is.EqualTo(27));
            Assert.That((await first).Entries, Has.Length.EqualTo(25));
            Assert.That((await second).Entries, Has.Length.EqualTo(2));
            var rows = JsonSerializer.SerializeToElement((await first).Entries.Concat((await second).Entries));
            Assert.That(rows[0].GetProperty("seconds").GetInt32(), Is.EqualTo(72000));
            Assert.That(rows[1].GetProperty("name").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(rows.EnumerateArray().Skip(2).Select(row => row.GetProperty("id").GetString()),
                Is.EqualTo(Enumerable.Range(1, 25).Select(i => $"Legacy{i:00}")));
        }
        await pair.CleanReturnAsync();
    }
}

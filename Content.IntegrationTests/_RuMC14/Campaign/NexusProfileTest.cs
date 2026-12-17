using System.Linq;
using System.Text.Json;
using System.Threading;
using Content.Server.Administration;
using Content.Server.Database;
using Content.Shared._RuCM.Kaban;
using Content.Shared._RMC14.Roles;
using Content.Shared.Players.PlayTimeTracking;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusProfileTest
{
    [Test]
    public async Task MenuUsesVisibleRolesWithTimeOrWhitelistRequirementsAndProfilesPageByDuration()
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
                .Where(job => job.Whitelisted || roles.GetRoleRequirements(job)?.Any(requirement =>
                    requirement is OverallPlaytimeRequirement or RoleTimeRequirement or DepartmentTimeRequirement
                        or TotalJobsTimeRequirement or TotalDepartmentsTimeRequirement) == true)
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
                    Assert.That(progress.GetProperty("roleId").GetString(), Is.EqualTo(id));
                    Assert.That(progress.GetProperty("whitelisted").GetBoolean(), Is.EqualTo(job.Whitelisted));
                    Assert.That(progress.GetProperty("whitelistEnabled").GetBoolean(),
                        Is.EqualTo(menu.GetProperty("whitelistEnabled").GetBoolean()));
                    if (!job.Whitelisted)
                    {
                        Assert.That(progress.GetProperty("requirements").GetArrayLength(), Is.Positive);
                        Assert.That(progress.GetProperty("hasAccess").GetBoolean(), Is.True);
                    }
                    foreach (var requirement in progress.GetProperty("requirements").EnumerateArray())
                        Assert.That(requirement.GetProperty("currentSeconds").GetInt64(), Is.Zero);
                }
            }

            var sample = expected.Values.First(job => prototypes.Index(job.PlayTimeTracker).ShowInStatsMenu);
            var allJobs = KabanJobCatalog.Jobs(prototypes);
            var whitelisted = allJobs.Where(api.NexusCanApplyForRole).ToArray();
            Assert.That(whitelisted, Is.Not.Empty);
            var grants = whitelisted.Select(job => job.ID).ToHashSet(StringComparer.Ordinal);
            var played = new Dictionary<string, TimeSpan>
            {
                [PlayTimeTrackingShared.TrackerOverall.Id] = TimeSpan.FromHours(5),
                [sample.PlayTimeTracker.Id] = TimeSpan.FromMinutes(15),
            };
            var applications = JsonSerializer.SerializeToElement(api.NexusRolePage(0, whitelist: true, grants: grants, times: played));
            Assert.That(applications.GetProperty("total").GetInt32(), Is.EqualTo(whitelisted.Length));
            foreach (var entry in applications.GetProperty("roles").EnumerateArray())
            {
                Assert.That(entry.GetProperty("whitelisted").GetBoolean(), Is.True);
                Assert.That(entry.GetProperty("hasAccess").GetBoolean(), Is.True);
                Assert.That(entry.GetProperty("canApply").GetBoolean(), Is.False);
            }

            var department = prototypes.EnumeratePrototypes<DepartmentPrototype>()
                .First(item => item.Roles.Any(role => role.Id == sample.ID));
            var seconds = department.Roles.Sum(role =>
                played.GetValueOrDefault(prototypes.Index(role).PlayTimeTracker.Id).TotalSeconds);
            Assert.That(api.NexusCurrentSeconds(new DepartmentTimeRequirement { Department = department.ID }, played),
                Is.EqualTo((long) seconds));
            Assert.That(api.NexusCurrentSeconds(new RoleTimeRequirement { Role = sample.PlayTimeTracker }, played),
                Is.EqualTo(900L));
            Assert.That(api.NexusCurrentSeconds(new OverallPlaytimeRequirement(), played), Is.EqualTo(18000L));

            // A group counts each tracker once even when several positions refer to it.
            var allTimes = prototypes.EnumeratePrototypes<PlayTimeTrackerPrototype>()
                .ToDictionary(tracker => tracker.ID, _ => TimeSpan.FromMinutes(1));
            var medical = new TotalJobsTimeRequirement { Group = "CMUJobsMedical" };
            var forces = new TotalDepartmentsTimeRequirement { Group = "CMUDepartmentsMilitary" };
            medical.Time = TimeSpan.FromSeconds(api.NexusCurrentSeconds(medical, allTimes));
            forces.Time = TimeSpan.FromSeconds(api.NexusCurrentSeconds(forces, allTimes));
            var entities = server.ResolveDependency<IEntityManager>();
            foreach (var group in new JobRequirement[] { medical, forces })
            {
                Assert.That(ServerApi.NexusRequiredTime(group), Is.GreaterThan(TimeSpan.Zero));
                Assert.That(group.Check(entities, prototypes, null, allTimes, out _), Is.True);
            }
            medical.Time += TimeSpan.FromSeconds(1);
            forces.Time += TimeSpan.FromSeconds(1);
            Assert.That(medical.Check(entities, prototypes, null, allTimes, out _), Is.False);
            Assert.That(forces.Check(entities, prototypes, null, allTimes, out _), Is.False);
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

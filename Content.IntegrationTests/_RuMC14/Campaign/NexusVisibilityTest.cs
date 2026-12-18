using System.Linq;
using System.Text.Json;
using Content.Server.Administration;
using Content.Server.Database;
using Content.Shared._RuCM.Kaban;
using Content.Shared.Players.PlayTimeTracking;
using Robust.Shared.Prototypes;
using PublicFields = Content.Server.Administration.ServerApi.PublicFields;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusVisibilityTest
{
    [Test]
    public void CategoryGrantsAreExplicitAndScopedToOnePlayer()
    {
        var user = Guid.NewGuid();
        var other = Guid.NewGuid();
        var settings = $" {other:D}=activity ; {user:D}=roles, characters ;";
        Assert.That(ServerApi.NexusVisibility(user, settings), Is.EqualTo(PublicFields.Roles | PublicFields.Characters));
        Assert.That(ServerApi.NexusVisibility(other, settings), Is.EqualTo(PublicFields.Activity));
        Assert.That(ServerApi.NexusVisibility(Guid.NewGuid(), settings), Is.EqualTo(PublicFields.None));
        Assert.That(ServerApi.NexusVisibility(Guid.Empty, $"{Guid.Empty:D}=roles"), Is.EqualTo(PublicFields.None));

        foreach (var invalid in new string?[]
                 {
                     null, "", "*=roles", $"{user:D}", $"{user:D}=*", $"{user:D}=roles,",
                     $"{user:D}=roles,roles", $"{user:D}=roles,unknown", $"{user:D}=characters;{user:D}=activity",
                 })
            Assert.That(ServerApi.NexusVisibility(user, invalid), Is.EqualTo(PublicFields.None));
    }

    [Test]
    public async Task PublicProjectionOmitsUnapprovedDataAndNeverSerializesDatabaseModels()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var api = server.ResolveDependency<ServerApi>();
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var user = Guid.NewGuid();
            var timers = KabanJobCatalog.Jobs(prototypes)
                .Where(job => prototypes.Index(job.PlayTimeTracker).ShowInStatsMenu && !job.Abstract)
                .Select(job => job.PlayTimeTracker.Id).Distinct().Select((tracker, i) => new PlayTime
                {
                    PlayerId = user, Tracker = tracker, TimeSpent = TimeSpan.FromSeconds(i + 1),
                }).ToList();
            timers.Add(new PlayTime { Tracker = "LegacyPrivate", TimeSpent = TimeSpan.FromDays(99) });
            timers.Add(new PlayTime { Tracker = PlayTimeTrackingShared.TrackerOverall.Id, TimeSpent = TimeSpan.FromDays(10) });
            var hidden = prototypes.EnumeratePrototypes<PlayTimeTrackerPrototype>().FirstOrDefault(t => !t.ShowInStatsMenu);
            if (hidden != null && hidden.ID != PlayTimeTrackingShared.TrackerOverall.Id)
                timers.Add(new PlayTime { Tracker = hidden.ID, TimeSpent = TimeSpan.FromDays(30) });

            var profiles = Enumerable.Range(1, 4).Reverse().Select(i => new Profile
            {
                Id = i + 100, Slot = i, CharacterName = $"Character {i}", Species = "Human", Age = 42,
                FullDescription = "Private description", FlavorText = "Private biography",
            }).ToList();
            profiles.Add(new Profile { Slot = 0, CharacterName = "Invalid profile", Species = "PrivateUnknownSpecies" });

            JsonElement View(PublicFields fields) =>
                JsonSerializer.SerializeToElement(api.NexusPublicView(fields, "Orion", timers, profiles, 17));
            static string[] Keys(JsonElement entry) => entry.EnumerateObject().Select(p => p.Name).ToArray();
            var basic = View(PublicFields.None);
            Assert.That(Keys(basic), Is.EquivalentTo(new[] { "account", "playtimeSeconds" }));
            Assert.That(basic.GetProperty("account").GetString(), Is.EqualTo("Orion"));
            Assert.That(basic.GetProperty("playtimeSeconds").GetInt64(), Is.EqualTo(864000));

            var activity = View(PublicFields.Activity);
            Assert.That(Keys(activity), Is.EquivalentTo(new[] { "account", "playtimeSeconds", "rounds30" }));
            Assert.That(activity.GetProperty("rounds30").GetInt32(), Is.EqualTo(17));

            var characters = View(PublicFields.Characters);
            Assert.That(Keys(characters), Is.EquivalentTo(new[] { "account", "playtimeSeconds", "characters" }));
            var people = characters.GetProperty("characters").EnumerateArray().ToArray();
            Assert.That(people, Has.Length.EqualTo(3));
            for (var i = 0; i < people.Length; i++)
            {
                Assert.That(Keys(people[i]), Is.EquivalentTo(new[] { "name", "species" }));
                Assert.That(people[i].GetProperty("name").GetString(), Is.EqualTo($"Character {i + 1}"));
                Assert.That(people[i].GetProperty("species").GetString(), Is.Not.Null.And.Not.Empty);
            }

            var roles = View(PublicFields.Roles);
            Assert.That(Keys(roles), Is.EquivalentTo(new[] { "account", "playtimeSeconds", "roles" }));
            var publicTimes = roles.GetProperty("roles").EnumerateArray().ToArray();
            Assert.That(publicTimes, Has.Length.EqualTo(3));
            foreach (var role in publicTimes)
            {
                Assert.That(Keys(role), Is.EquivalentTo(new[] { "name", "seconds" }));
                Assert.That(role.GetProperty("name").GetString(), Is.Not.Null.And.Not.Empty);
                Assert.That(role.GetProperty("seconds").GetInt64(), Is.LessThan(864000L));
            }
            Assert.That(publicTimes.Select(r => r.GetProperty("seconds").GetInt64()), Is.Ordered.Descending);

            var full = View(PublicFields.Roles | PublicFields.Characters | PublicFields.Activity);
            Assert.That(Keys(full), Is.EquivalentTo(new[] { "account", "playtimeSeconds", "roles", "characters", "rounds30" }));
            Assert.That(full.GetRawText(), Does.Not.Contain("Private").And.Not.Contain(user.ToString()));
        });
        await pair.CleanReturnAsync();
    }
}

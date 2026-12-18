using System.Linq;
using System.Text.Json;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Rules;
using Content.Shared._RuCM.Kaban;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusLiveTest
{
    [Test]
    public void SlotsSumAcrossStationsButUnlimitedWinsAndZeroIsClosed()
    {
        var slots = new Dictionary<string, int?>();
        ServerApi.AddNexusSlots(slots, "Medic", 2);
        ServerApi.AddNexusSlots(slots, "Medic", 1);
        ServerApi.AddNexusSlots(slots, "Pilot", 0);
        ServerApi.AddNexusSlots(slots, "Marine", null);
        ServerApi.AddNexusSlots(slots, "Marine", 1);
        Assert.That(slots["Medic"], Is.EqualTo(3));
        Assert.That(slots["Marine"], Is.Null);
        Assert.That(slots.ContainsKey("Pilot"), Is.False);
        ServerApi.AddNexusSlots(slots, "Medic", null);
        Assert.That(slots["Medic"], Is.Null);
    }

    [Test]
    public async Task LiveListsOnlyPublicChoicesAndSuppressesSlotsWithoutAdmission()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var api = server.ResolveDependency<ServerApi>();
        var player = new NetUserId(Guid.NewGuid());
        await server.WaitAssertion(() =>
        {
            var key = api.NexusWatchKey(player);
            Assert.That(api.NexusWatchKey(player), Is.EqualTo(key));
            Assert.That(api.NexusWatchKey(new NetUserId(Guid.NewGuid())), Is.Not.EqualTo(key));
            Assert.That(key, Is.Not.EqualTo(api.NexusDutyKey(player)));

            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var components = server.ResolveDependency<IComponentFactory>();
            var maps = JsonSerializer.SerializeToElement(api.NexusMapPage(0));
            Assert.That(maps.GetProperty("total").GetInt32(), Is.Positive);
            foreach (var map in maps.GetProperty("maps").EnumerateArray())
            {
                var id = map.GetProperty("id").GetString()!;
                var entity = prototypes.Index<EntityPrototype>(id);
                Assert.That(entity.TryComp(out RMCPlanetMapPrototypeComponent? planet, components), Is.True);
                Assert.That(planet!.InRotation, Is.True);
                Assert.That(map.GetProperty("name").GetString(), Is.Not.Empty);
            }

            JsonElement Read(bool catalog, int offset = 0, string? job = null, string? search = null) =>
                JsonSerializer.SerializeToElement(api.NexusLiveSnapshot(player, null, catalog, offset, job, search));
            var snapshot = Read(false);
            Assert.That(snapshot.GetProperty("round").GetInt32(), Is.EqualTo(server.System<GameTicker>().RoundId));
            Assert.That(snapshot.GetProperty("jobs").GetArrayLength(), Is.Zero);
            Assert.That(snapshot.GetRawText(), Does.Not.Contain(player.UserId.ToString()));
            Assert.That(snapshot.GetProperty("watchKey").GetString(), Is.EqualTo(key));
            var visible = KabanJobCatalog.Jobs(prototypes).Where(job => !job.Abstract && job.SetPreference && !job.Hidden)
                .Select(job => job.ID).ToHashSet();
            var total = Read(true).GetProperty("total").GetInt32();
            Assert.That(total, Is.Positive);
            var seen = new HashSet<string>();
            for (var offset = 0; offset < total; offset += 25)
            {
                var page = Read(true, offset).GetProperty("jobs");
                Assert.That(page.GetArrayLength(), Is.EqualTo(Math.Min(total - offset, 25)));
                foreach (var row in page.EnumerateArray())
                {
                    var id = row.GetProperty("id").GetString()!;
                    Assert.That(visible.Contains(id) && seen.Add(id), Is.True);
                    Assert.That(row.GetProperty("open").GetBoolean(), Is.False);
                    Assert.That(row.GetProperty("slots").GetInt32(), Is.Zero);
                }
            }
            Assert.That(Read(false, job: "CMUYautjaAncient").GetProperty("jobs").GetArrayLength(), Is.Zero);
            Assert.That(Read(true, search: "NexusUnknownJob").GetProperty("total").GetInt32(), Is.Zero);
            Assert.That(Read(false, job: seen.First()).GetProperty("jobs").GetArrayLength(), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}

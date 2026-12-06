using Content.Client.StatusIcon;
using Content.IntegrationTests.Fixtures;
using Content.Server.Antag;
using Content.Server.Station.Systems;
using Content.Shared.Antag;
using Content.Shared.CMU14.Insurgency;
using Content.Shared.CMU14.Threats.Mobs.CLF;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.StatusIcon;

namespace Content.IntegrationTests.CMU14.Round.Antags;

[TestFixture]
public sealed class CMUTeamIconTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task IndependentAntagsRespectCellJobs()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var session = ServerSession!;
            var minds = Server.System<SharedMindSystem>();
            var mind = minds.GetOrCreateMind(session.UserId);
            minds.TransferTo(mind, SSpawnAtPosition("CMMobHuman", map.GridCoords));
            var roles = Server.System<SharedRoleSystem>();
            var selection = Server.System<AntagSelectionSystem>();
            foreach (var job in new[] { "AU14JobCLFCellLeader", "AU14JobCLFMachineGunner", "AU14JobCivilianColonist" })
            {
                roles.MindAddJobRole(mind, jobPrototype: job);
                foreach (var id in new[] { "RunawaySynth", "Replicant", "Rider" })
                    Assert.That(selection.IsMindValid(session, SProtoMan.Index<AntagSpecifierPrototype>(id)),
                        Is.EqualTo(job == "AU14JobCivilianColonist"), $"{job} rolling {id}");
                roles.MindRemoveRole<JobRoleComponent>(mind);
            }
        });
    }

    [Test]
    public async Task OverheadIconsFollowMembership()
    {
        var map = await Pair.CreateTestMap();
        EntityUid boss = default, goon = default, cultist = default, cellmate = default, synth = default;
        await Server.WaitPost(() =>
        {
            var spawning = Server.System<StationSpawningSystem>();
            EntityUid SpawnJob(string job) =>
                spawning.SpawnPlayerMob(map.GridCoords, job, new HumanoidCharacterProfile(), station: null);

            boss = SpawnJob("AU14JobMobBoss");
            goon = SpawnJob("AU14JobMobGoon");
            cellmate = SpawnJob("AU14JobCLFCellLeader");
            cultist = SpawnJob("AU14JobCLFGuerilla");
            var member = SComp<CLFMemberComponent>(cultist);
            var cult = SProtoMan.Index<CMUInsurgencyFactionPrototype>("CMUInsforChildrenOfNeroid");
            member.StatusIcon = cult.Definition.Metadata.StatusIcon!.Value;
            SEntMan.Dirty(cultist, member);

            synth = SpawnJob("AU14JobCivilianColonist");
            SEntMan.AddComponents(synth, SProtoMan.Index<AntagSpecifierPrototype>("RunawaySynth").Components);
        });

        foreach (var viewer in new[] { boss, goon, cellmate, synth })
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, viewer));
            await Pair.RunUntilSynced();
            await Client.WaitAssertion(() =>
            {
                var icons = Client.System<StatusIconSystem>();
                void Check(EntityUid target, string prototype, bool expected)
                {
                    var uid = ToClientUid(target);
                    var artwork = CProtoMan.Index<FactionIconPrototype>(prototype).Icon;
                    var marker = icons.GetStatusIcons(uid).Single(icon => icon.Icon == artwork);
                    Assert.That(icons.IsVisible(CEntity<MetaDataComponent>(uid), marker), Is.EqualTo(expected),
                        $"Viewer {viewer}, marker {prototype}");
                }

                Check(boss, "CMUMobBossIcon", viewer == goon || viewer == boss);
                Check(goon, "CMUMobGoonIcon", viewer == goon || viewer == boss);
                Check(cultist, "CultistFaction", viewer == cellmate);
            });
        }
    }
}

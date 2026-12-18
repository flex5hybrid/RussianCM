#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.CMU14.Threats;
using Content.Server.CMU14.Threats.Mobs.WorkingJoe.Shipment;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Server.Mind;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Round.Antags.EarlyWarning;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe.Hijack;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Threats.WorkingJoes;

/// <summary>
/// The real Working Joes shipment through the deployment pipeline: every held voter is seated, beyond the party's
/// own body count; the held leader takes the leader body and lands as an Early Warning Joe; the shipment never
/// arrives before the 16 minute mark; a force that skips the interest gate keeps its volunteers through the spawn
/// delay; and an unclaimed leader body does not hold the shipment's promotion back.
/// </summary>
[TestFixture]
public sealed class WorkingJoesShipmentSeatingTest
{
    private static readonly ProtoId<JobPrototype> ThreatLeaderJob = "AU14JobThreatLeader";
    private static readonly ProtoId<JobPrototype> ThreatMemberJob = "AU14JobThreatMember";
    private static readonly ProtoId<ThreatPrototype> Threat = "CMUThreatWorkingJoesShipment";
    private const string Rule = "CMUWorkingJoesShipmentRule";
    private const string Leader = "CMUMobHijackedJoeLeader";
    private const string Member = "CMUMobHijackedJoe";
    private const int Voters = 13;

    [Test]
    public async Task EveryHeldVoterIsSeatedAndTheHeldLeaderIsPromoted()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            Connected = true,
            Dirty = true,
            DummyTicker = false,
        });

        var server = pair.Server;
        var voters = await server.AddDummySessions(Voters);
        await pair.RunUntilSynced();

        await server.WaitAssertion(() =>
        {
            // The integration ticker ignores SetGamePreset.
            typeof(GameTicker).GetProperty(nameof(GameTicker.CurrentPreset))!
                .SetValue(server.System<GameTicker>(), server.ResolveDependency<IPrototypeManager>().Index<GamePresetPrototype>("ColonyFall"));
            var entMan = server.EntMan;
            var threat = server.ProtoMan.Index(Threat);
            Assert.That(threat.SpawnDelayMin, Is.GreaterThanOrEqualTo(16 * 60),
                "the shipment never lands before the 16 minute mark");
            Assert.That(threat.SpawnDelayMax, Is.GreaterThanOrEqualTo(threat.SpawnDelayMin));

            // 80 players: the party itself is one leader and four members
            var party = server.ProtoMan.Index(threat.RoundStartSpawn!.Value);
            Assert.That(ThreatVoteSelection.CalculateBodyCount(party, 80).Total, Is.LessThan(Voters),
                "the test needs more voters than the party's own bodies");

            server.CfgMan.SetCVar(CCVars.FTLArrivalTime, 0.5f);
            server.CfgMan.SetCVar(CCVars.FTLCooldown, 1f);

            entMan.System<SharedMapSystem>().CreateMap(out var planet);
            entMan.SpawnEntity("CMDropshipDestination", new MapCoordinates(Vector2.Zero, planet));

            var ticker = entMan.System<GameTicker>();
            var assignedJobs = new Dictionary<NetUserId, (ProtoId<JobPrototype>?, EntityUid)>();
            foreach (var voter in voters)
            {
                ticker.JoinAsObserver(voter);
                assignedJobs[voter.UserId] = (voter == voters[0] ? ThreatLeaderJob : ThreatMemberJob, EntityUid.Invalid);
            }

            entMan.System<ThreatSystem>().SpawnThreatFromVote(
                threat,
                planet,
                assignedJobs,
                voters.Select(voter => voter.UserId).ToList(),
                playerCount: 80);
        });

        await pair.RunSeconds(5);

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var minds = entMan.System<SharedMindSystem>();
            var owned = new HashSet<EntityUid>();
            foreach (var voter in voters)
            {
                var mindId = minds.GetMind(voter.UserId);
                Assert.That(mindId, Is.Not.Null, $"{voter.Name} has no mind");
                var body = entMan.GetComponent<MindComponent>(mindId!.Value).OwnedEntity;
                Assert.That(body, Is.Not.Null, $"{voter.Name} was not seated");
                var proto = entMan.GetComponent<MetaDataComponent>(body!.Value).EntityPrototype?.ID;
                Assert.That(proto, Is.EqualTo(voter == voters[0] ? Leader : Member), $"{voter.Name} sits in the wrong body");
                Assert.That(owned.Add(body.Value), Is.True, "two voters share one body");
            }

            var leaderMind = minds.GetMind(voters[0].UserId)!.Value;
            var leaderBody = entMan.GetComponent<MindComponent>(leaderMind).OwnedEntity!.Value;
            Assert.Multiple(() =>
            {
                Assert.That(entMan.HasComponent<EWJoeComponent>(leaderBody), "the seated leader lands as an Early Warning Joe");
                Assert.That(entMan.System<SharedRoleSystem>().MindHasRole<EWJoeRoleComponent>(leaderMind),
                    "with the Early Warning Joe's mind role");
            });
        });

        await pair.CleanReturnAsync();
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task AGateLessForceKeepsItsVolunteersThroughTheDelay(bool requireInterest, bool kept)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, DummyTicker = false });
        var server = pair.Server;

        // nobody is connected under this ID, so it is never eligible while the force waits
        var absent = new NetUserId(Guid.NewGuid());
        IReadOnlySet<NetUserId>? deployedWith = null;
        uint id = 0;

        await server.WaitPost(() =>
        {
            id = server.EntMan.System<ForceInterestSystem>().QueueDeployment(
                "test force",
                new Dictionary<string, int> { [Member] = 1 },
                interested =>
                {
                    deployedWith = interested.ToHashSet();
                    return Completed();
                },
                ready: false,
                interested: new[] { absent },
                requireInterest: requireInterest);
        });

        await pair.RunSeconds(3);

        await server.WaitAssertion(() =>
        {
            var forces = server.EntMan.System<ForceInterestSystem>();
            Assert.That(deployedWith, Is.Null, "a force that is not ready does not deploy");
            forces.SetReady(id);
        });

        await pair.RunSeconds(3);

        await server.WaitAssertion(() =>
        {
            if (kept)
            {
                Assert.That(deployedWith, Is.Not.Null, "a gate-less force deploys once ready");
                Assert.That(deployedWith, Does.Contain(absent), "and still carries every volunteer it was queued with");
            }
            else
            {
                Assert.That(deployedWith, Is.Null, "a gated force with no eligible volunteer stays queued");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AnUnclaimedLeaderDoesNotHoldThePromotionBack()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;

        await server.WaitAssertion(() =>
        {
            // The integration ticker ignores SetGamePreset.
            typeof(GameTicker).GetProperty(nameof(GameTicker.CurrentPreset))!
                .SetValue(server.System<GameTicker>(), server.ResolveDependency<IPrototypeManager>().Index<GamePresetPrototype>("ColonyFall"));
            var minds = entities.System<MindSystem>();
            var roles = entities.System<SharedRoleSystem>();
            var shipment = entities.System<WorkingJoesShipmentRuleSystem>();

            var leader = entities.SpawnEntity(Leader, map.GridCoords);
            var members = new List<EntityUid>();
            for (var i = 0; i < 4; i++)
            {
                var member = entities.SpawnEntity(Member, map.GridCoords);
                minds.TransferTo(minds.CreateMind(null, Member), member);
                members.Add(member);
            }

            var rule = entities.GetComponent<CMUWorkingJoesShipmentRuleComponent>(entities.SpawnEntity(Rule, MapCoordinates.Nullspace));
            shipment.Deploy(rule, new[] { leader }, members);

            Assert.Multiple(() =>
            {
                Assert.That(members.Count(member => entities.HasComponent<EWJoeComponent>(member)), Is.EqualTo(rule.EWJoeTarget),
                    "seated members take every promotion, the absent leader's included");
                Assert.That(entities.HasComponent<EWJoeComponent>(leader), Is.False);
            });

            var late = minds.CreateMind(null, "Late leader");
            minds.TransferTo(late, leader);
            Assert.Multiple(() =>
            {
                Assert.That(entities.HasComponent<EWJoeComponent>(leader), Is.False,
                    "the shipment already has its Early Warning Joes");
                Assert.That(roles.MindHasRole<CMUHijackedJoeRoleComponent>(late.Owner), Is.True,
                    "so a late leader plays a hijacked Joe");
            });
        });

        await pair.CleanReturnAsync();
    }

    private static IEnumerator<ForceDeploymentStep> Completed()
    {
        yield return ForceDeploymentStep.Completed;
    }
}

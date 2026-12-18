using Content.Server.GameTicking;
using Content.Server.Station.Systems;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._RuMC14.Embassies;

public sealed partial class EmbassyStaffSystem : EntitySystem
{
    [Dependency] private StationJobsSystem _jobs = default!;
    [Dependency] private StationSystem _stations = default!;

    private static readonly (ProtoId<JobPrototype> Ambassador, ProtoId<JobPrototype> Officer)[] EmbassyJobs =
    [
        ("AU14JobCivilianAmbassadorCCA", "RuCMJobEmbassyIntelligenceCCA"),
        ("AU14JobCivilianAmbassadorICSC", "RuCMJobEmbassyIntelligenceICSC"),
        ("AU14JobCivilianAmbassadorTWE", "RuCMJobEmbassyIntelligenceTWE"),
        ("AU14JobCivilianAmbassadorUA", "RuCMJobEmbassyIntelligenceUA"),
        ("AU14JobCivilianAmbassadorUPP", "RuCMJobEmbassyIntelligenceUPP"),
    ];

    public override void Initialize()
    {
        SubscribeLocalEvent<RulePlayerSpawningEvent>(OnRoundPlayersSpawning);
    }

    private void OnRoundPlayersSpawning(RulePlayerSpawningEvent args)
    {
        foreach (var station in _stations.GetStations())
        {
            foreach (var (ambassador, officer) in EmbassyJobs)
            {
                if (!_jobs.TryGetJobSlot(station, ambassador.Id, out var slots) || slots == 0)
                    continue;

                _jobs.TrySetJobSlot(station, officer.Id, 1, true);
                _jobs.SetRoundStartJobSlot(station, officer, 1);
            }
        }
    }
}

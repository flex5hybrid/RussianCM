using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.Roles;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Server.Roles.Jobs;
using Content.Shared.CMU14;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Objectives.Components;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._RuMC14.Survivors;

[RegisterComponent]
public sealed partial class RuCMRescueSurvivorComponent : Component;

[RegisterComponent]
public sealed partial class RuCMExpeditionRescueConditionComponent : Component;

public sealed partial class ExpeditionRescueSystem : EntitySystem
{
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private JobSystem _jobs = default!;
    [Dependency] private RoundJobProfileSystem _profiles = default!;

    private readonly HashSet<EntityUid> _survivorMinds = new();
    private readonly HashSet<EntityUid> _briefedExpedition = new();
    private static readonly EntProtoId ExpeditionDuty = "RuCMObjectiveExpeditionRescue";
    private static readonly EntProtoId SurvivorDuty = "RuCMObjectiveSurvivorEvacuation";

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUSurvivorPartySpawnedEvent>(OnSurvivorsSpawned);
        SubscribeLocalEvent<RuCMRescueSurvivorComponent, MindAddedMessage>(OnSurvivorClaimed);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawn);
        SubscribeLocalEvent<RuCMExpeditionRescueConditionComponent, ObjectiveGetProgressEvent>(OnGetProgress);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _survivorMinds.Clear();
            _briefedExpedition.Clear();
        });
    }

    private bool IsDistress => (_ticker.CurrentPreset ?? _ticker.Preset)?.ID == "DistressSignal";

    private void OnSurvivorsSpawned(ref CMUSurvivorPartySpawnedEvent args)
    {
        if (!IsDistress || args.Party.ID is not ("CMUBosenmoriColonists" or "CMULasalleSurv"))
            return;

        foreach (var survivor in args.Survivors)
        {
            EnsureComp<RuCMRescueSurvivorComponent>(survivor);
            if (_mind.TryGetMind(survivor, out var id, out var mind))
                BriefSurvivor((id, mind));
        }
    }

    private void OnSurvivorClaimed(Entity<RuCMRescueSurvivorComponent> survivor, ref MindAddedMessage args)
    {
        BriefSurvivor(args.Mind);
    }

    private void BriefSurvivor(Entity<MindComponent> mind)
    {
        if (!_survivorMinds.Add(mind))
            return;

        _mind.TryAddObjective(mind, mind.Comp, SurvivorDuty);
        if (_survivorMinds.Count != 1)
            return;

        foreach (var expedition in _briefedExpedition)
        {
            if (TryComp(expedition, out MindComponent? other))
                _mind.TryAddObjective(expedition, other, ExpeditionDuty);
        }
    }

    private void OnPlayerSpawn(PlayerSpawnCompleteEvent args)
    {
        if (!IsDistress || args.JobId is not {} id || !ProtoMan.TryIndex<JobPrototype>(id, out var job) ||
            _profiles.GetRoundSide(job, id) != RoundJobSide.Govfor ||
            !_mind.TryGetMind(args.Mob, out var mind, out var component) || !_briefedExpedition.Add(mind))
            return;

        if (_survivorMinds.Count > 0)
            _mind.TryAddObjective(mind, component, ExpeditionDuty);
    }

    private bool IsEvacuated(MindComponent mind)
    {
        return mind.OwnedEntity is {} body && !TerminatingOrDeleted(body) && _mob.IsAlive(body) &&
            Transform(body).GridUid is {} grid && TryComp<ShipFactionComponent>(grid, out var ship) &&
            string.Equals(ship.Faction, "govfor", StringComparison.OrdinalIgnoreCase);
    }

    private void OnGetProgress(Entity<RuCMExpeditionRescueConditionComponent> objective, ref ObjectiveGetProgressEvent args)
    {
        if (_survivorMinds.Contains(args.MindId))
        {
            args.Progress = IsEvacuated(args.Mind) ? 1f : 0f;
            return;
        }

        var evacuated = 0;
        foreach (var mind in _survivorMinds)
        {
            if (TryComp(mind, out MindComponent? component) && IsEvacuated(component))
                evacuated++;
        }

        args.Progress = _survivorMinds.Count == 0 ? 0 : (float) evacuated / _survivorMinds.Count;
    }
}

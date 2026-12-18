using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Pathfinding;
using Content.Shared.CMU14.Medical.Medibot;
using Content.Shared.Interaction;

namespace Content.Server.CMU14.Medical.Medibot;

/// <summary>The medibot is switched on and not knocked out by an EMP.</summary>
public sealed partial class CMUMedibotActivePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entMan = default!;
    private CMUMedibotSystem _medibot = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _medibot = sysManager.GetEntitySystem<CMUMedibotSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _entMan.TryGetComponent(owner, out CMUMedibotComponent? bot) && _medibot.IsActive((owner, bot));
    }
}

/// <summary>Picks the patient (see <see cref="CMUMedibotSystem.FindPatients"/>) the bot can actually reach.</summary>
public sealed partial class CMUMedibotPickPatientOperator : HTNOperator
{
    [Dependency] private IEntityManager _entMan = default!;
    private CMUMedibotSystem _medibot = default!;
    private PathfindingSystem _pathfinding = default!;

    [DataField(required: true)]
    public string TargetKey = string.Empty;

    [DataField(required: true)]
    public string TargetMoveKey = string.Empty;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _medibot = sysManager.GetEntitySystem<CMUMedibotSystem>();
        _pathfinding = sysManager.GetEntitySystem<PathfindingSystem>();
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entMan.TryGetComponent(owner, out CMUMedibotComponent? bot))
            return (false, null);

        foreach (var patient in _medibot.FindPatients((owner, bot)))
        {
            var path = await _pathfinding.GetPath(owner, patient, SharedInteractionSystem.InteractionRange - 1f, cancelToken);
            if (path.Result == PathResult.NoPath)
                continue;

            return (true, new Dictionary<string, object>
            {
                { TargetKey, patient },
                { TargetMoveKey, _entMan.GetComponent<TransformComponent>(patient).Coordinates },
                { NPCBlackboard.PathfindKey, path },
            });
        }

        return (false, null);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_entMan.TryGetComponent(owner, out CMUMedibotComponent? bot) &&
            blackboard.TryGetValue<EntityUid>(TargetKey, out var patient, _entMan))
        {
            _medibot.SetPatient((owner, bot), patient);
        }
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Holds still for CM13's three-second injection, then doses the patient.</summary>
public sealed partial class CMUMedibotTreatOperator : HTNOperator
{
    [Dependency] private IEntityManager _entMan = default!;
    private CMUMedibotSystem _medibot = default!;

    [DataField(required: true)]
    public string TargetKey = string.Empty;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _medibot = sysManager.GetEntitySystem<CMUMedibotSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entMan.TryGetComponent(owner, out CMUMedibotComponent? bot) ||
            !blackboard.TryGetValue<EntityUid>(TargetKey, out var patient, _entMan))
        {
            return HTNOperatorStatus.Failed;
        }

        var ent = (owner, bot);
        var result = bot.Injecting ? _medibot.UpdateTreatment(ent, patient) : _medibot.BeginTreatment(ent, patient);
        return result switch
        {
            CMUMedibotSystem.TreatResult.Running => HTNOperatorStatus.Continuing,
            CMUMedibotSystem.TreatResult.Finished => HTNOperatorStatus.Finished,
            _ => HTNOperatorStatus.Failed,
        };
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_entMan.TryGetComponent(owner, out CMUMedibotComponent? bot))
            _medibot.EndTreatment((owner, bot));

        blackboard.Remove<EntityUid>(TargetKey);
    }
}

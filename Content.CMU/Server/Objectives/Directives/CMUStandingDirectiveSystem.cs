using Content.Server.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.CMU14.Objectives.Directives;
using Content.Shared.Objectives.Components;

namespace Content.Server.CMU14.Objectives.Directives;

public sealed partial class CMUStandingDirectiveSystem : EntitySystem
{
    [Dependency] private MindSystem _mind = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUStandingDirectiveConditionComponent, ObjectiveGetProgressEvent>(OnGetProgress);
        SubscribeLocalEvent<CMUGrantObjectivesComponent, MindAddedMessage>(OnMindAdded);
    }

    private void OnGetProgress(Entity<CMUStandingDirectiveConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = 0f;
    }

    private void OnMindAdded(Entity<CMUGrantObjectivesComponent> ent, ref MindAddedMessage args)
    {
        if (ent.Comp.Granted)
            return;

        ent.Comp.Granted = true;
        foreach (var objective in ent.Comp.Objectives)
        {
            _mind.TryAddObjective(args.Mind.Owner, args.Mind.Comp, objective);
        }
    }
}

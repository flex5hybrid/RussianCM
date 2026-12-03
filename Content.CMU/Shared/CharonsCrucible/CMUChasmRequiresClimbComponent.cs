using System.Numerics;
using Content.Shared.Climbing.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
/// A chasm walled in by a climbable rim (the engineer ruins' large pit): only what is over the hole at
/// <see cref="HoleOffset"/> falls in, and mobs only once they have climbed up onto the rim.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUChasmRequiresClimbComponent : Component
{
    /// <summary>Centre of the hole relative to the entity.</summary>
    [DataField]
    public Vector2 HoleOffset = new(1, 1);

    /// <summary>Wide enough that the step trigger accepts a climber as soon as they touch the hole fixture.</summary>
    [DataField]
    public float HoleRadius = 0.85f;
}

public sealed partial class CMUChasmRequiresClimbSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        // Cancelling the attempt (not the fall) keeps the trigger armed while someone walks across the rim.
        SubscribeLocalEvent<CMUChasmRequiresClimbComponent, StepTriggerAttemptEvent>(OnStepTriggerAttempt);
    }

    private void OnStepTriggerAttempt(Entity<CMUChasmRequiresClimbComponent> ent, ref StepTriggerAttemptEvent args)
    {
        if (HasComp<MobStateComponent>(args.Tripper) &&
            (!TryComp(args.Tripper, out ClimbingComponent? climbing) || !climbing.IsClimbing))
        {
            args.Cancelled = true;
            return;
        }

        var hole = _transform.ToMapCoordinates(Transform(ent).Coordinates.Offset(ent.Comp.HoleOffset));
        var pos = _transform.GetMapCoordinates(args.Tripper);
        if (hole.MapId != pos.MapId || (hole.Position - pos.Position).Length() > ent.Comp.HoleRadius)
            args.Cancelled = true;
    }
}

using Content.Shared.Interaction;

namespace Content.Shared._RMC14.Xenonids.Eye;

public sealed partial class QueenEyeSystem
{
    [Dependency] private SharedInteractionSystem _whisperInteraction = default!;

    public bool CanWhisperFromEye(Entity<QueenEyeActionComponent> queen, EntityUid eye, EntityUid target, float range)
    {
        return !TerminatingOrDeleted(eye) &&
               _transform.InRange(eye, target, range) &&
               _whisperInteraction.IsAccessible(eye, target) &&
               CanSeeTarget(queen.AsNullable(), target);
    }
}

using Content.Shared.Throwing;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Shared.CMU14.Xenomorphs.Lunge;

// Poses at the start of one physics substep. Discarded when the lunge ends.
[RegisterComponent, Access(typeof(CMUWarriorLungeSystem))]
public sealed partial class CMUWarriorLungeStepComponent : Component
{
    public ThrownItemComponent? Flight;
    public MapCoordinates Origin;
    public Transform WarriorStart;
    public readonly Dictionary<EntityUid, Transform> TargetStarts = new();
}

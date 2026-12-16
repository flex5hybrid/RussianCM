using Content.Shared.Throwing;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Shared._RMC14.Xenonids.Lunge;

public sealed partial class XenoActiveLungeComponent
{
    internal ThrownItemComponent? LungeThrow;
    internal bool ContactResolved;

    // Server-only, scoped to this throw. Prediction still uses the live collision sweep.
    internal (Transform Pose, EntityCoordinates LastPosition)? Grace;
}

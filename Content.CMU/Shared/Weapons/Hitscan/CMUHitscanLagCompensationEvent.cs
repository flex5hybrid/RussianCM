using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Shared.CMU14.Weapons.Hitscan;

/// <summary>
/// Raised (broadcast) by the hitscan raycast with everything the ray hit, so the server can replace lag-compensated
/// targets with where the shooter saw them when they fired.
/// Ported from Starlight (https://github.com/ss14Starlight/space-station-14).
/// </summary>
[ByRefEvent]
public record struct CMUHitscanLagCompensationEvent(
    EntityUid Shooter,
    EntityUid Ignored,
    MapId MapId,
    Vector2 Origin,
    Vector2 Direction,
    float MaxDistance,
    int CollisionMask,
    List<RayCastResults> Results);

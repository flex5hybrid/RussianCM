// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.OrbitalCannon;
using Robust.Shared.Map;

namespace Content.Shared.CMU14.OrbitalCannon;

public readonly record struct OrbitalCannonPendingImpact(
    TimeSpan At,
    OrbitalCannonExplosion Step,
    MapCoordinates MapCoordinates,
    EntityCoordinates Coordinates
);

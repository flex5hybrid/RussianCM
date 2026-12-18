// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Server._RMC14.Explosion;
namespace Content.Server.CMU14.Explosion;

[ByRefEvent]
public record struct CMUExplosionVisualsFinishedEvent(float Lifetime);

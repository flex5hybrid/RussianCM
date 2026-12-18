// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
namespace Content.Client.CMU14.Particles;

/// <summary>
/// Raised on a gun after its muzzle flash effect has been spawned & positioned on the client.
/// </summary>
[ByRefEvent]
public readonly record struct CMUMuzzleFlashCreatedEvent(EntityUid Flash, Angle Angle);

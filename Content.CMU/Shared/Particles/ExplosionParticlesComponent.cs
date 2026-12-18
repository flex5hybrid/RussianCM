// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
namespace Content.Shared.CMU14.Particles;

/// <summary>
/// Particle effects played at an explosions epicenter, picked by epicenter power.
/// </summary>
[RegisterComponent]
[Access(Other = AccessPermissions.ReadExecute)]
public sealed partial class ExplosionParticlesComponent : Component
{
    [DataField(required: true)]
    public List<ExplosionParticleTier> Tiers = new();

    [DataField]
    public bool SmokeWave = true;
}

// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

/// <summary>
/// Plays tiny tier of explosion particle set where this entity spawns.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(Other = AccessPermissions.ReadExecute)]
public sealed partial class ParticleExplosionOnSpawnComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public EntProtoId<ExplosionParticlesComponent> Particles;

    [DataField, AutoNetworkedField]
    public float Probability = 1f;
}

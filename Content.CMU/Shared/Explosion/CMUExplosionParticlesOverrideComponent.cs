// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Explosion;
using Content.Shared.CMU14.Particles;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Explosion;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedRMCExplosionSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class CMUExplosionParticlesOverrideComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public EntProtoId<ExplosionParticlesComponent> Particles;
}

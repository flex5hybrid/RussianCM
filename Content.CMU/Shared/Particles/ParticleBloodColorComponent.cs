// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Particles;

/// <summary>
/// Blood color used by blood particles, for mobs whose blood isnt a bloodstream reagent.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(ParticleBloodColorSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class ParticleBloodColorComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public Color Color;

    [DataField, AutoNetworkedField]
    public bool SplatterOnHit = true;
}

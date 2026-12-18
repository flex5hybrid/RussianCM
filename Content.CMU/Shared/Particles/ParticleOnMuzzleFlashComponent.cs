// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

/// <summary>
/// Spawns particle effect at muzzle each time gun shows muzzle flash.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(Other = AccessPermissions.ReadExecute)]
public sealed partial class ParticleOnMuzzleFlashComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public List<ProtoId<ParticleEffectPrototype>> Effects = new();

    [DataField, AutoNetworkedField]
    public Color? ColorOverride;

    [DataField, AutoNetworkedField]
    public bool Reverse;

    /// <summary>
    ///     CMU14: sprite effects spawned instead when the player has particles off, one per tile out from the gun
    ///     along the emit direction (a launcher's backblast smoke behind the shooter).
    /// </summary>
    [DataField, AutoNetworkedField]
    public List<EntProtoId> ParticlesOffFallback = new();
}

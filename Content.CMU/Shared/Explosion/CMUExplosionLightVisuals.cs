// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Explosion;
namespace Content.Shared.CMU14.Explosion;

[DataDefinition]
public sealed partial class CMUExplosionLightVisuals
{
    [DataField]
    public float PowerPerEnergy = 100;

    [DataField]
    public float MinEnergy = 1;

    [DataField]
    public float MaxEnergy = 8;

    [DataField]
    public float FlashMultiplier = 1.5f;

    [DataField]
    public TimeSpan FlashDuration = TimeSpan.FromSeconds(0.1);

    [DataField]
    public float StartRadiusMultiplier = 0.7f;
}

// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Explosion;
using Content.Shared.CMU14.Explosion;
using Content.Shared.CMU14.Particles;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

// ReSharper disable CheckNamespace
namespace Content.Shared.Explosion;

public sealed partial class ExplosionPrototype
{
    [DataField]
    public float PowerPerIntensity;

    [DataField]
    public List<string> SmokeStates = new();

    [DataField]
    public SoundSpecifier? BigSound;

    [DataField]
    public float BigSoundMinPower = 300;

    [DataField]
    public ResPath? SparkTexturePath;

    [DataField]
    public List<string> SparkStates = new();

    [DataField]
    public EntProtoId<ExplosionParticlesComponent>? Particles;

    [DataField]
    public CMUExplosionSmokeVisuals Smoke = new();

    [DataField]
    public CMUExplosionSparkVisuals Sparks = new();

    [DataField]
    public CMUExplosionShockWaveVisuals ShockWave = new();

    [DataField]
    public CMUExplosionLightVisuals Light = new();

    [DataField]
    public CMUExplosionScorch Scorch = new();
}

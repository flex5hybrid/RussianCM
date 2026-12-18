// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Explosion;
namespace Content.Shared.CMU14.Explosion;

[DataDefinition]
public sealed partial class CMUExplosionScorch
{
    [DataField]
    public string HeavyDecalTag = "RMCScorch";

    [DataField]
    public string LightDecalTag = "RMCScorchSmall";

    [DataField]
    public float HeavyPower = 200;

    [DataField]
    public float LightPower = 100;

    [DataField]
    public int CoreRings = 1;

    [DataField]
    public float NoiseFrequency = 0.18f;

    [DataField]
    public float FullCoveragePower = 600;

    [DataField]
    public float MinCoverage = 0.35f;

    [DataField]
    public float MaxCoverage = 0.85f;

    [DataField]
    public float Jitter = 0.25f;

    [DataField]
    public float MinAlpha = 0.6f;

    [DataField]
    public float MinBrightness = 0.8f;

    [DataField]
    public TimeSpan RingDelay = TimeSpan.FromSeconds(0.015);
}

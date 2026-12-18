// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Explosion;
namespace Content.Shared.CMU14.Explosion;

[DataDefinition]
public sealed partial class CMUExplosionShockWaveVisuals
{
    [DataField]
    public float MinPower = 150;

    [DataField]
    public float PowerPerRadius = 60;

    [DataField]
    public TimeSpan DurationPerRadius = TimeSpan.FromSeconds(0.05);

    [DataField]
    public float StartRadius = 0.5f;

    [DataField]
    public float EndRadiusMultiplier = 0.75f;

    [DataField]
    public float FalloffPower = 40;

    [DataField]
    public float Sharpness = 10;

    [DataField]
    public float Width = 0.8f;

    [DataField]
    public float DampStartPower = 300;

    [DataField]
    public float DampFullPower = 1000;

    [DataField]
    public float MinStrength = 0.35f;
}

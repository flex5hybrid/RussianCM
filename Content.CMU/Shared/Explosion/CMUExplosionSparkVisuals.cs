// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Explosion;
namespace Content.Shared.CMU14.Explosion;

[DataDefinition]
public sealed partial class CMUExplosionSparkVisuals
{
    [DataField]
    public float MinPower = 300;

    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(0.15);

    [DataField]
    public float PowerPerStreak = 25;

    [DataField]
    public int MinStreaks = 12;

    [DataField]
    public int MaxStreaks = 24;

    [DataField]
    public float PowerPerTile = 100;

    [DataField]
    public float MinReach = 2;

    [DataField]
    public float MaxReach = 6;

    [DataField]
    public float Length = 1;

    [DataField]
    public float Width = 0.35f;
}

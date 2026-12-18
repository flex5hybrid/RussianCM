using Content.Shared.Damage;
using Content.Shared.Vehicle.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
///     Molten lava from LV-376 (cmss13-devs/cmss13#12741), set on a tile with <c>cmuLava</c>.
///     Mobs wading in hiss, burn, catch fire and are dragged down; items left in it burn away.
///     Anything matching <see cref="Cover"/> anchored on the tile (catwalks) makes it safe.
/// </summary>
[DataDefinition]
public sealed partial class CMULavaTile
{
    [DataField]
    public DamageSpecifier Damage = new() { DamageDict = { ["Heat"] = 2 } };

    [DataField]
    public TimeSpan DamageEvery = TimeSpan.FromSeconds(1);

    /// <summary>Damage multipliers by whitelist; the first match wins.</summary>
    [DataField]
    public List<CMULavaDamageMultiplier> Multipliers = new();

    /// <summary>
    ///     Burn damage dealt every <see cref="DamageEvery"/> to a vehicle with any part of its footprint on uncovered
    ///     lava, once its wheels or tracks have burnt out (see <see cref="VehicleWheelDamage"/>). Goes through the
    ///     hull's own resistances (vans take double Heat). CMU's; CM13 has no vehicles here. Vehicles with
    ///     <see cref="CMULavaProtectionComponent"/> (the RT-01) are spared.
    /// </summary>
    [DataField]
    public DamageSpecifier VehicleDamage = new() { DamageDict = { ["Heat"] = 25 } };

    /// <summary>
    ///     Integrity burnt off every fitted wheel or track each <see cref="DamageEvery"/>. Lava eats the running gear
    ///     first; only when none of it still works does <see cref="VehicleDamage"/> go to the hull.
    /// </summary>
    [DataField]
    public float VehicleWheelDamage = 20f;

    /// <summary>Fire stacks added each time a mob wades onto a new lava tile.</summary>
    [DataField]
    public int IgniteIntensity = 30;

    [DataField]
    public int IgniteDuration = 30;

    /// <summary>Walk and sprint speed multiplier while in the lava: a 42% slowdown (was 65%, cut by 35%).</summary>
    [DataField]
    public float SpeedModifier = 0.5775f;

    /// <summary>Extra speed multipliers on top of <see cref="SpeedModifier"/> by whitelist; the first match wins.</summary>
    [DataField]
    public List<CMULavaDamageMultiplier> SpeedMultipliers = new();

    /// <summary>
    ///     Per-second speed multiplier for a vehicle driving through uncovered lava, by weight class, like
    ///     <c>VehicleWaterSlowTile</c>. Heavier vehicles plough through better. CMU's; CM13 has no vehicles here.
    /// </summary>
    [DataField]
    public Dictionary<VehicleWeightClass, float> VehicleSpeedFactors = new()
    {
        [VehicleWeightClass.Weak] = 0.35f,
        [VehicleWeightClass.Light] = 0.45f,
        [VehicleWeightClass.Medium] = 0.55f,
        [VehicleWeightClass.Heavy] = 0.65f,
    };

    /// <summary>Anchored entities on the same tile that make the lava safe to cross (catwalks).</summary>
    [DataField]
    public EntityWhitelist? Cover;

    [DataField]
    public SoundSpecifier? BurnSound = new SoundPathSpecifier("/Audio/CMU14/CharonsCrucible/Ambience/lava_burn.ogg",
        AudioParams.Default.WithVolume(-3f).WithVariation(0.1f));

    [DataField]
    public LocId BurnPopup = "cmu-charons-crucible-lava-burn";

    /// <summary>Chance of being warned about the drag of the lava when wading in.</summary>
    [DataField]
    public float WarnChance = 0.1f;

    [DataField]
    public LocId WarnPopup = "cmu-charons-crucible-lava-slow";

    /// <summary>
    ///     How long an item left in the lava burns before it's gone. CM13 has no item burning; this is CMU's,
    ///     modelled on acid melting items.
    /// </summary>
    [DataField]
    public TimeSpan ItemBurnTime = TimeSpan.FromSeconds(9);

    [DataField]
    public EntProtoId ItemBurnEffect = "CMUEffectLavaItemBurning";

    [DataField]
    public LocId ItemIgnitePopup = "cmu-charons-crucible-lava-item-ignite";

    [DataField]
    public LocId ItemMeltPopup = "cmu-charons-crucible-lava-item-melt";
}

[DataDefinition]
public sealed partial class CMULavaDamageMultiplier
{
    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    [DataField(required: true)]
    public float Multiplier = 1f;
}

/// <summary>A soft glow a tile casts into the lighting, like <c>TileEmission</c> on an entity.</summary>
[DataDefinition]
public sealed partial class CMUTileEmission
{
    [DataField(required: true)]
    public Color Color = Color.Transparent;

    [DataField]
    public float Range = 0.25f;
}

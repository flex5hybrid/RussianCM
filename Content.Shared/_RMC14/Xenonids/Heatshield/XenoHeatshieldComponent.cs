using Content.Shared.Alert;
using Content.Shared.Damage;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._RMC14.Xenonids.Heatshield;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(XenoHeatshieldSystem), Other = AccessPermissions.Read)]
public sealed partial class XenoHeatshieldComponent : Component
{
    [DataField, AutoNetworkedField]
    public float FireDamageMultiplier = 0.5f;

    [DataField, AutoNetworkedField]
    public DamageSpecifier BurningMeleeDamage = new()
    {
        DamageDict = { ["Heat"] = 3 },
    };

    // Heat resource.
    [DataField, AutoNetworkedField]
    public float Heat;

    [DataField, AutoNetworkedField]
    public float MaxHeat = 1000f;

    // Heat generation.
    [DataField, AutoNetworkedField]
    public float PassiveHeatPerIntensity = 0.25f;

    [DataField, AutoNetworkedField]
    public float AbsorbHeatCoefficient = 1f / 40f;

    [DataField, AutoNetworkedField]
    public int AbsorbRadius = 2; // Chebyshev.

    [DataField, AutoNetworkedField]
    public TimeSpan AbsorbInterval = TimeSpan.FromSeconds(1);

    [DataField, AutoNetworkedField]
    public TimeSpan AbsorbMaxDrainPerPulse = TimeSpan.FromSeconds(120);

    // Absorb state.
    [DataField, AutoNetworkedField]
    public bool Absorbing;

    // Overheat.
    [DataField, AutoNetworkedField]
    public bool Overheated;

    [DataField, AutoNetworkedField]
    public TimeSpan OverheatRecoveryTime = TimeSpan.FromSeconds(30);

    [DataField, AutoNetworkedField]
    public float OverheatHeatDecayPerSecond = 5f;

    [DataField, AutoNetworkedField]
    public TimeSpan OverheatDecayDelay = TimeSpan.FromSeconds(10);

    [DataField, AutoNetworkedField]
    public float OverheatWarningThreshold = 900f;

    [DataField, AutoNetworkedField]
    public float OverheatWarningReset = 850f;

    // Heat aura.
    [DataField, AutoNetworkedField]
    public float AuraWarningFraction = 0.9f;

    [DataField, AutoNetworkedField]
    public Color WarningAuraColor = Color.FromHex("#FF8C1A");

    [DataField, AutoNetworkedField]
    public Color OverheatAuraColor = Color.FromHex("#FF2A1A");

    [DataField, AutoNetworkedField]
    public float AuraOutlineWidth = 2f;

    [DataField, AutoNetworkedField]
    public ProtoId<AlertPrototype> Alert = "XenoHeat";

    // Passives.
    [DataField, AutoNetworkedField]
    public float SpeedBonusAtMax = 0.5f;

    [DataField, AutoNetworkedField]
    public float BurningSpeedBonus = 0.1f;

    [DataField, AutoNetworkedField]
    public float ArmorPenaltyAtMax = 0.5f;

    [DataField, AutoNetworkedField]
    public float AbsorbReductionBase = 0.30f;

    [DataField, AutoNetworkedField]
    public float AbsorbReductionAtMax = 0.15f;

    // Abilities.
    [DataField, AutoNetworkedField]
    public int FuelJumpHeatCost = 300;

    [DataField, AutoNetworkedField]
    public int FuelJumpDistance = 6;

    [DataField, AutoNetworkedField]
    public TimeSpan FuelJumpChargeTime = TimeSpan.FromSeconds(1);

    [DataField, AutoNetworkedField]
    public float FuelJumpDashSpeed = 18f;

    [DataField, AutoNetworkedField]
    public TimeSpan FuelJumpTrailLifetime = TimeSpan.FromSeconds(10);

    [DataField, AutoNetworkedField]
    public EntProtoId FuelJumpTrailProto = "RMCTileFireFuelTrail";

    [DataField, AutoNetworkedField]
    public int FireSweepMinHeat = 150;

    [DataField, AutoNetworkedField]
    public EntProtoId FireSweepFireProto = "RMCTileFireHeatSweep";

    [DataField, AutoNetworkedField]
    public TimeSpan FireSweepTileLifetime = TimeSpan.FromSeconds(10);

    [DataField, AutoNetworkedField]
    public float FireSweepDirectHitMultiplier = 0.5f;

    [DataField, AutoNetworkedField]
    public float FireSweepTileDamage = 0.25f;

    // Server-only runtime timers.
    public TimeSpan NextHeatTick;
    public TimeSpan LastCombatAt;
    public TimeSpan OverheatDecayAt;
    public bool HeatWarningShown;
    public bool AddedDashIgnitionImmunity;
    public bool AddedDashTileFireImmunity;
    public TimeSpan FireImmunityUntil;
    public int AuraTier;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(XenoHeatshieldSystem))]
public sealed partial class XenoThermoregulatingComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField]
    public TimeSpan ExpiresAt;

    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 1.35f;

    [DataField, AutoNetworkedField]
    public float AttackRateMultiplier = 1.2f;
}

[RegisterComponent]
public sealed partial class XenoFuelJumpingComponent : Component
{
    public TimeSpan ExpiresAt;
}

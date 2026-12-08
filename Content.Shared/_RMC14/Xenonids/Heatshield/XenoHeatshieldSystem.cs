using System.Linq;
using System.Numerics;
using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Aura;
using Content.Shared._RMC14.Damage;
using Content.Shared._RMC14.Map;
using Content.Shared._RMC14.OnCollide;
using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Crest;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Alert;
using Content.Shared.Atmos.Components;
using Content.Shared.CMU14.Atmos;
using Content.Shared.CMU14.Chemistry.Fuel;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Rounding;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Shared._RMC14.Xenonids.Heatshield;

public sealed partial class XenoHeatshieldSystem : EntitySystem
{
    private const string FireSpewEffectPrototype = "RMCEffectXenoFireSpew";
    private static readonly SoundSpecifier FireSpewSound = new SoundCollectionSpecifier("RMCFlamerShoot",
        AudioParams.Default.WithVolume(-6f).WithVariation(0.05f));

    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private AlertsSystem _alerts = default!;
    [Dependency] private CMArmorSystem _armor = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedAuraSystem _aura = default!;
    [Dependency] private XenoCrestSystem _crest = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private EntityLookupSystem _entityLookup = default!;
    [Dependency] private SharedRMCFlammableSystem _flammable = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedOnCollideSystem _onCollide = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private RMCMapSystem _rmcMap = default!;
    [Dependency] private SharedRMCActionsSystem _rmcActions = default!;
    [Dependency] private RMCSlowSystem _slow = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private XenoSystem _xeno = default!;

    private const float BileSprayTileRadius = 0.65f;
    private const int BileSprayLength = 3; // CMU14: triple the original one-row reach.

    private readonly HashSet<Entity<FlammableComponent>> _nearbyFlammables = new();
    private readonly HashSet<Entity<TileFireComponent>> _nearbyTileFires = new();
    private readonly HashSet<EntityUid> _bileSprayTargets = new();
    private readonly List<EntityCoordinates> _bileSprayTiles = new(); // CMU14

    public override void Initialize()
    {
        SubscribeLocalEvent<XenoHeatshieldComponent, MapInitEvent>(OnHeatshieldMapInit);
        SubscribeLocalEvent<XenoHeatshieldComponent, ComponentRemove>(OnHeatshieldRemove);
        SubscribeLocalEvent<XenoHeatshieldComponent, DamageModifyAfterResistEvent>(OnDamageModifyAfterResist);
        SubscribeLocalEvent<XenoHeatshieldComponent, DamageChangedEvent>(OnHeatshieldDamageChanged);
        SubscribeLocalEvent<XenoHeatshieldComponent, GetMeleeDamageEvent>(OnGetMeleeDamage);
        SubscribeLocalEvent<XenoHeatshieldComponent, MeleeHitEvent>(OnHeatshieldMeleeHit);
        SubscribeLocalEvent<XenoHeatshieldComponent, CMGetArmorEvent>(OnHeatshieldGetArmor);
        SubscribeLocalEvent<XenoHeatshieldComponent, RefreshMovementSpeedModifiersEvent>(OnHeatshieldRefreshSpeed);
        SubscribeLocalEvent<XenoHeatshieldComponent, XenoToggleCrestAttemptEvent>(OnHeatshieldToggleCrestAttempt);
        SubscribeLocalEvent<XenoHeatshieldComponent, MobStateChangedEvent>(OnHeatshieldMobStateChanged);
        SubscribeLocalEvent<ActionComponent, RMCActionUseAttemptEvent>(OnActionUseAttemptWhileAbsorbing);

        SubscribeLocalEvent<XenoHeatshieldComponent, XenoAbsorbActionEvent>(OnAbsorbAction);
        SubscribeLocalEvent<XenoHeatshieldComponent, XenoFuelJumpActionEvent>(OnFuelJumpAction);
        SubscribeLocalEvent<XenoHeatshieldComponent, XenoFuelJumpDoAfterEvent>(OnFuelJumpDoAfter);
        SubscribeLocalEvent<XenoHeatshieldComponent, XenoFireSweepActionEvent>(OnFireSweepAction);

        SubscribeLocalEvent<XenoHeatshieldComponent, XenoVomitBileActionEvent>(OnVomitBileAction);
        SubscribeLocalEvent<XenoHeatshieldComponent, XenoSelfImmolateActionEvent>(OnSelfImmolateAction);
        SubscribeLocalEvent<XenoHeatshieldComponent, XenoSelfImmolateDoAfterEvent>(OnSelfImmolateDoAfter);
        SubscribeLocalEvent<XenoHeatshieldComponent, XenoThermoregulationActionEvent>(OnThermoregulationAction);
        SubscribeLocalEvent<XenoThermoregulatingComponent, GetMeleeAttackRateEvent>(OnThermoregulatingGetMeleeAttackRate);
        SubscribeLocalEvent<XenoThermoregulatingComponent, RefreshMovementSpeedModifiersEvent>(OnThermoregulatingRefreshSpeed);
    }

    #region Passives

    private void OnHeatshieldMapInit(Entity<XenoHeatshieldComponent> xeno, ref MapInitEvent args)
    {
        UpdateHeatAlert(xeno);
    }

    private void OnHeatshieldRemove(Entity<XenoHeatshieldComponent> xeno, ref ComponentRemove args)
    {
        _alerts.ClearAlert((xeno.Owner, null), xeno.Comp.Alert);
    }

    private void UpdateHeatAlert(Entity<XenoHeatshieldComponent> xeno)
    {
        if (xeno.Comp.MaxHeat <= 0)
            return;

        var max = _alerts.GetMaxSeverity(xeno.Comp.Alert);
        var severity = max - ContentHelpers.RoundToLevels(xeno.Comp.Heat, xeno.Comp.MaxHeat, max + 1);
        var message = $"{(int) xeno.Comp.Heat} / {(int) xeno.Comp.MaxHeat}";
        _alerts.ShowAlert((xeno.Owner, null), xeno.Comp.Alert, (short) severity, dynamicMessage: message);
    }

    private void OnDamageModifyAfterResist(Entity<XenoHeatshieldComponent> xeno, ref DamageModifyAfterResistEvent args)
    {
        args.Damage = new DamageSpecifier(args.Damage);
        var heatMultiplier = xeno.Comp.Overheated ? 1f : xeno.Comp.FireDamageMultiplier;
        var absorbReduction = 0f;
        if (xeno.Comp.Absorbing)
        {
            var t = HeatFraction(xeno.Comp);
            absorbReduction = xeno.Comp.AbsorbReductionBase +
                              (xeno.Comp.AbsorbReductionAtMax - xeno.Comp.AbsorbReductionBase) * t;
        }

        foreach (var type in args.Damage.DamageDict.Keys.ToArray())
        {
            if (type == "Heat")
                args.Damage.DamageDict[type] *= heatMultiplier;

            if (absorbReduction > 0)
                args.Damage.DamageDict[type] *= 1f - absorbReduction;
        }
    }

    private void OnHeatshieldGetArmor(Entity<XenoHeatshieldComponent> xeno, ref CMGetArmorEvent args)
    {
        var penalty = xeno.Comp.Overheated
            ? xeno.Comp.ArmorPenaltyAtMax
            : xeno.Comp.ArmorPenaltyAtMax * HeatFraction(xeno.Comp);

        if (penalty <= 0)
            return;

        args = args with { ArmorModifier = args.ArmorModifier * (1 - penalty) };
    }

    private void OnHeatshieldRefreshSpeed(Entity<XenoHeatshieldComponent> xeno, ref RefreshMovementSpeedModifiersEvent args)
    {
        var speed = 1f + xeno.Comp.SpeedBonusAtMax * HeatFraction(xeno.Comp);
        if (_flammable.IsOnFire((xeno.Owner, null)))
            speed *= 1f + xeno.Comp.BurningSpeedBonus;

        args.ModifySpeed(speed, speed);
    }

    private void OnHeatshieldDamageChanged(Entity<XenoHeatshieldComponent> xeno, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased)
            xeno.Comp.LastCombatAt = _timing.CurTime;
    }

    private void OnHeatshieldMeleeHit(Entity<XenoHeatshieldComponent> xeno, ref MeleeHitEvent args)
    {
        if (args.IsHit)
            xeno.Comp.LastCombatAt = _timing.CurTime;
    }

    private void OnHeatshieldToggleCrestAttempt(Entity<XenoHeatshieldComponent> xeno, ref XenoToggleCrestAttemptEvent args)
    {
        if (xeno.Comp.Absorbing)
            args.Cancelled = true;
    }

    private void OnActionUseAttemptWhileAbsorbing(Entity<ActionComponent> action, ref RMCActionUseAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (!TryComp<XenoHeatshieldComponent>(args.User, out var heatshield) || !heatshield.Absorbing)
            return;

        if (_actions.GetEvent(action.Owner) is not (XenoRestActionEvent
            or XenoFuelJumpActionEvent
            or XenoFireSweepActionEvent
            or XenoSelfImmolateActionEvent))
        {
            return;
        }

        args.Cancelled = true;
        _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-absorbing-cant-use"), args.User, args.User, PopupType.SmallCaution);
    }

    private void OnHeatshieldMobStateChanged(Entity<XenoHeatshieldComponent> xeno, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Critical && args.NewMobState != MobState.Dead)
            return;

        // Losing the shield on crit also drops the crest, absorption and its damage reduction.
        SetAbsorbing(xeno, false);
    }

    private void OnGetMeleeDamage(Entity<XenoHeatshieldComponent> xeno, ref GetMeleeDamageEvent args)
    {
        if (!_flammable.IsOnFire((xeno.Owner, null)))
            return;

        args.Damage += xeno.Comp.BurningMeleeDamage;
    }

    #endregion

    #region Heat tick

    public override void Update(float frameTime)
    {
        var time = _timing.CurTime;
        UpdateFuelJump(time);

        if (_net.IsClient)
            return;

        var query = EntityQueryEnumerator<XenoHeatshieldComponent>();
        while (query.MoveNext(out var uid, out var heatshield))
        {
            if ((heatshield.AddedDashIgnitionImmunity || heatshield.AddedDashTileFireImmunity) &&
                time >= heatshield.FireImmunityUntil)
            {
                ClearDashFireImmunity((uid, heatshield));
            }

            if (time < heatshield.NextHeatTick)
                continue;

            heatshield.NextHeatTick = time + heatshield.AbsorbInterval;
            TickHeat((uid, heatshield), time);
        }

        var thermoQuery = EntityQueryEnumerator<XenoThermoregulatingComponent>();
        while (thermoQuery.MoveNext(out var uid, out var thermo))
        {
            if (time < thermo.ExpiresAt)
                continue;

            RemCompDeferred<XenoThermoregulatingComponent>(uid);
            _flammable.Extinguish((uid, null));
            _speed.RefreshMovementSpeedModifiers(uid);
        }
    }

    private void UpdateFuelJump(TimeSpan time)
    {
        var fuelJumpQuery = EntityQueryEnumerator<XenoFuelJumpingComponent>();
        while (fuelJumpQuery.MoveNext(out var uid, out var fuelJump))
        {
            if (time >= fuelJump.ExpiresAt)
            {
                StopFuelJump(uid);
                RemCompDeferred<XenoFuelJumpingComponent>(uid);
                continue;
            }

            if (!TryComp<XenoHeatshieldComponent>(uid, out var heatshield))
            {
                RemCompDeferred<XenoFuelJumpingComponent>(uid);
                continue;
            }

            // The trail is server-authoritative; the client only predicts movement and the stop.
            if (_net.IsClient)
                continue;

            var tile = _rmcMap.SnapToGrid(_transform.GetMoverCoordinates(uid));
            if (_rmcMap.HasAnchoredEntityEnumerator<TileFireComponent>(tile))
                continue;

            SpawnTrailFire(tile, (uid, heatshield));
        }
    }

    private void StopFuelJump(EntityUid uid)
    {
        if (!TryComp<PhysicsComponent>(uid, out var physics))
            return;

        _physics.SetLinearVelocity(uid, Vector2.Zero, body: physics);
        _physics.SetBodyStatus(uid, physics, BodyStatus.OnGround);
    }

    private void TickHeat(Entity<XenoHeatshieldComponent> xeno, TimeSpan time)
    {
        var oldHeat = xeno.Comp.Heat;
        var oldOverheated = xeno.Comp.Overheated;

        if (xeno.Comp.Absorbing)
            AbsorbPulse(xeno, time);

        if (_flammable.IsOnFire((xeno.Owner, null)) &&
            TryComp<OnFireComponent>(xeno, out var onFire) &&
            onFire.Intensity > 0)
        {
            xeno.Comp.Heat += onFire.Intensity * xeno.Comp.PassiveHeatPerIntensity;
        }

        if (!xeno.Comp.Overheated && xeno.Comp.Heat >= xeno.Comp.MaxHeat)
        {
            xeno.Comp.Overheated = true;
            xeno.Comp.LastCombatAt = time;
            xeno.Comp.OverheatDecayAt = time + xeno.Comp.OverheatDecayDelay;
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-overheat"), xeno, xeno, PopupType.LargeCaution);
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-armor-melts"), xeno, xeno, PopupType.LargeCaution);
        }

        if (xeno.Comp.Overheated && time >= xeno.Comp.OverheatDecayAt)
            xeno.Comp.Heat -= xeno.Comp.OverheatHeatDecayPerSecond;

        xeno.Comp.Heat = Math.Clamp(xeno.Comp.Heat, 0, xeno.Comp.MaxHeat);

        if (!xeno.Comp.HeatWarningShown && xeno.Comp.Heat >= xeno.Comp.OverheatWarningThreshold)
        {
            xeno.Comp.HeatWarningShown = true;
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-too-hot"), xeno, xeno, PopupType.SmallCaution);
        }
        else if (xeno.Comp.HeatWarningShown && xeno.Comp.Heat < xeno.Comp.OverheatWarningReset)
        {
            xeno.Comp.HeatWarningShown = false;
        }

        if (xeno.Comp.Overheated &&
            time - xeno.Comp.LastCombatAt >= xeno.Comp.OverheatRecoveryTime)
        {
            xeno.Comp.Overheated = false;
            xeno.Comp.OverheatDecayAt = TimeSpan.Zero;
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-recovered"), xeno, xeno);
        }

        UpdateHeatAura(xeno);
        UpdateHeatAlert(xeno);

        var heatChanged = MathF.Abs(xeno.Comp.Heat - oldHeat) > 0.001f;
        if (!heatChanged && xeno.Comp.Overheated == oldOverheated)
            return;

        Dirty(xeno);
        _speed.RefreshMovementSpeedModifiers(xeno.Owner);
        _armor.UpdateArmorValue((xeno, null));
    }

    private void AbsorbPulse(Entity<XenoHeatshieldComponent> xeno, TimeSpan time)
    {
        var coords = _transform.GetMoverCoordinates(xeno);
        var origin = _transform.ToMapCoordinates(coords);
        var radius = xeno.Comp.AbsorbRadius + 0.5f;
        var gained = 0f;

        _nearbyTileFires.Clear();
        _entityLookup.GetEntitiesInRange(coords, radius, _nearbyTileFires);
        foreach (var (uid, tileFire) in _nearbyTileFires)
        {
            if (!TryComp<RMCIgniteOnCollideComponent>(uid, out var ignite) || ignite.Intensity <= 0)
                continue;

            var remaining = tileFire.SpawnedAt + tileFire.Duration - time;
            if (remaining <= TimeSpan.Zero)
            {
                QueueDel(uid);
                continue;
            }

            var fraction = AbsorbDistanceFraction(origin, uid);
            if (fraction <= 0)
                continue;

            var baseline = EnsureComp<TileFireAbsorbBaselineComponent>(uid);
            if (baseline.Baseline <= TimeSpan.Zero)
                baseline.Baseline = remaining;

            var drain = Math.Min(
                Math.Min(baseline.Baseline.TotalSeconds * fraction, remaining.TotalSeconds),
                xeno.Comp.AbsorbMaxDrainPerPulse.TotalSeconds);

            if (drain <= 0)
                continue;

            tileFire.Duration -= TimeSpan.FromSeconds(drain);
            Dirty(uid, tileFire);
            gained += (float) drain * ignite.Intensity * xeno.Comp.AbsorbHeatCoefficient;

            if (tileFire.Duration <= TimeSpan.Zero)
                QueueDel(uid);
        }

        _nearbyFlammables.Clear();
        _entityLookup.GetEntitiesInRange(coords, radius, _nearbyFlammables);
        foreach (var (uid, flammable) in _nearbyFlammables)
        {
            if (!_hive.FromSameHive(xeno.Owner, uid) ||
                (!flammable.OnFire && flammable.FireStacks <= 0))
            {
                continue;
            }

            if (!TryComp<OnFireComponent>(uid, out var onFire) || onFire.Intensity <= 0)
                continue;

            // Same-hive fire stacks (including the defender's own) drain at 50% of the maximum
            // per pulse, so a fully burning hivemate is extinguished in two absorb ticks.
            var drain = MathF.Min(flammable.FireStacks, flammable.MaximumFireStacks * 0.5f);
            if (drain <= 0)
                continue;

            _flammable.SetFireStacks((uid, flammable), MathF.Max(0f, flammable.FireStacks - drain));
            gained += drain * onFire.Intensity * xeno.Comp.AbsorbHeatCoefficient;
        }

        if (gained <= 0)
            return;

        xeno.Comp.Heat = Math.Clamp(xeno.Comp.Heat + gained, 0, xeno.Comp.MaxHeat);
    }

    private float AbsorbDistanceFraction(MapCoordinates origin, EntityUid target)
    {
        var position = _transform.GetWorldPosition(target);
        var dx = MathF.Abs(position.X - origin.Position.X);
        var dy = MathF.Abs(position.Y - origin.Position.Y);
        var distance = (int) MathF.Round(MathF.Max(dx, dy));

        return distance switch
        {
            0 => 1f,
            1 => 0.5f,
            2 => 0.25f,
            _ => 0f,
        };
    }

    #endregion

    #region Abilities

    private void OnAbsorbAction(Entity<XenoHeatshieldComponent> xeno, ref XenoAbsorbActionEvent args)
    {
        if (args.Handled)
            return;

        if (!_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        SetAbsorbing(xeno, !xeno.Comp.Absorbing);

        _popup.PopupEntity(
            Loc.GetString(xeno.Comp.Absorbing
                ? "cm-xeno-heatshield-absorb-on"
                : "cm-xeno-heatshield-absorb-off"),
            xeno,
            xeno);
    }

    private void SetAbsorbing(Entity<XenoHeatshieldComponent> xeno, bool absorbing)
    {
        if (xeno.Comp.Absorbing == absorbing)
            return;

        xeno.Comp.Absorbing = absorbing;

        if (TryComp<XenoCrestComponent>(xeno, out var crest))
            _crest.SetLowered((xeno.Owner, crest), absorbing);

        Dirty(xeno);

        foreach (var action in _rmcActions.GetActionsWithEvent<XenoAbsorbActionEvent>(xeno))
        {
            _actions.SetToggled(action.AsNullable(), absorbing);
        }
    }

    private void OnFuelJumpAction(Entity<XenoHeatshieldComponent> xeno, ref XenoFuelJumpActionEvent args)
    {
        if (args.Handled)
            return;

        if (xeno.Comp.Heat < xeno.Comp.FuelJumpHeatCost)
        {
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-not-enough-heat"), xeno, xeno);
            return;
        }

        if (!_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        xeno.Comp.Heat -= xeno.Comp.FuelJumpHeatCost;
        xeno.Comp.LastCombatAt = _timing.CurTime;

        Dirty(xeno);
        UpdateHeatAura(xeno);
        UpdateHeatAlert(xeno);
        _speed.RefreshMovementSpeedModifiers(xeno.Owner);
        _armor.UpdateArmorValue((xeno, null));

        // Charge up briefly before dashing, like the crusher charge.
        var doAfter = new DoAfterArgs(
            EntityManager,
            xeno,
            xeno.Comp.FuelJumpChargeTime,
            new XenoFuelJumpDoAfterEvent(GetNetCoordinates(args.Target)),
            xeno)
        {
            Hidden = true,
        };

        _slow.TryRoot(xeno, TimeSpan.FromSeconds(0.6f), refresh: false, applyChemical: true);
        _doAfter.TryStartDoAfter(doAfter);
    }

    private void OnFuelJumpDoAfter(Entity<XenoHeatshieldComponent> xeno, ref XenoFuelJumpDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;

        var coords = _transform.GetMoverCoordinates(xeno);
        var origin = _transform.ToMapCoordinates(coords);
        var from = _transform.ToMapCoordinates(GetCoordinates(args.Coordinates));
        var direction = GetDashDirection(origin, from, xeno);
        var distance = (float) xeno.Comp.FuelJumpDistance;

        var ray = new CollisionRay(origin.Position, direction, (int) CollisionGroup.Impassable);
        foreach (var hit in _physics.IntersectRayWithPredicate(origin.MapId, ray, distance, e => !Transform(e).Anchored))
        {
            distance = MathF.Max(1f, hit.Distance - 0.5f);
            break;
        }

        GrantDashFireImmunity(xeno);

        if (_net.IsServer)
        {
            // The trail is laid down as the xeno actually moves, so diagonal dashes light the tiles passed through.
            SpawnTrailFire(coords, xeno);
        }

        // Move with a physics velocity instead of the throwing system. Throwing a mob adds a temporary
        // throw fixture and rebuilds contacts on landing, which can leave stale contacts for client
        // prediction to process.
        if (TryComp<PhysicsComponent>(xeno, out var physics))
        {
            _physics.SetLinearVelocity(xeno, direction * xeno.Comp.FuelJumpDashSpeed, body: physics);
            _physics.SetBodyStatus(xeno, physics, BodyStatus.InAir);
        }

        var dashDuration = TimeSpan.FromSeconds(MathF.Max(0.1f, distance / xeno.Comp.FuelJumpDashSpeed));
        EnsureComp<XenoFuelJumpingComponent>(xeno).ExpiresAt = _timing.CurTime + dashDuration;
    }

    private void SpawnTrailFire(EntityCoordinates coords, Entity<XenoHeatshieldComponent> xeno)
    {
        if (_net.IsClient || !CanIgniteTile(coords))
            return;

        var fire = Spawn(xeno.Comp.FuelJumpTrailProto, coords);
        if (TryComp<TileFireComponent>(fire, out var tileFire))
        {
            tileFire.SpawnedAt = _timing.CurTime;
            tileFire.Duration = xeno.Comp.FuelJumpTrailLifetime;
            Dirty(fire, tileFire);
        }
    }

    private void GrantDashFireImmunity(Entity<XenoHeatshieldComponent> xeno)
    {
        if (_net.IsClient)
            return;

        xeno.Comp.AddedDashIgnitionImmunity = false;
        xeno.Comp.AddedDashTileFireImmunity = false;

        if (!HasComp<RMCImmuneToIgnitionComponent>(xeno))
        {
            EnsureComp<RMCImmuneToIgnitionComponent>(xeno);
            xeno.Comp.AddedDashIgnitionImmunity = true;
        }

        if (!HasComp<RMCImmuneToFireTileDamageComponent>(xeno))
        {
            EnsureComp<RMCImmuneToFireTileDamageComponent>(xeno);
            xeno.Comp.AddedDashTileFireImmunity = true;
        }

        xeno.Comp.FireImmunityUntil = _timing.CurTime + xeno.Comp.FuelJumpTrailLifetime + TimeSpan.FromSeconds(1);
    }

    private void ClearDashFireImmunity(Entity<XenoHeatshieldComponent> xeno)
    {
        if (xeno.Comp.AddedDashIgnitionImmunity)
            RemCompDeferred<RMCImmuneToIgnitionComponent>(xeno);

        if (xeno.Comp.AddedDashTileFireImmunity)
            RemCompDeferred<RMCImmuneToFireTileDamageComponent>(xeno);

        xeno.Comp.AddedDashIgnitionImmunity = false;
        xeno.Comp.AddedDashTileFireImmunity = false;
    }

    private void OnFireSweepAction(Entity<XenoHeatshieldComponent> xeno, ref XenoFireSweepActionEvent args)
    {
        if (args.Handled)
            return;

        if (xeno.Comp.Heat < xeno.Comp.FireSweepMinHeat)
        {
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-not-enough-heat"), xeno, xeno);
            return;
        }

        if (!_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        xeno.Comp.LastCombatAt = _timing.CurTime;

        var t = HeatFraction(xeno.Comp);
        var intensity = (int) MathF.Round(8f + 32f * MathF.Sqrt(t));
        var burnDuration = (int) MathF.Round(8f + 42f * t);
        var lifetime = xeno.Comp.FireSweepTileLifetime;
        var tiles = Math.Max(1, (int) MathF.Ceiling(17f * t));

        xeno.Comp.Heat = 0;
        Dirty(xeno);
        _speed.RefreshMovementSpeedModifiers(xeno.Owner);
        _armor.UpdateArmorValue((xeno, null));
        UpdateHeatAura(xeno);
        UpdateHeatAlert(xeno);

        var origin = _transform.GetMapCoordinates(xeno);
        var target = _transform.ToMapCoordinates(args.Target);
        var direction = GetCardinalDirection(origin, target, xeno);
        var coords = _transform.GetMoverCoordinates(xeno);

        if (_net.IsClient)
            return;

        var chain = _onCollide.SpawnChain();
        EnsureComp<TimedDespawnComponent>(chain.Owner).Lifetime = (float) lifetime.TotalSeconds + 5f;

        var spawned = 0;
        foreach (var offset in GetFireSweepOffsets(direction))
        {
            if (spawned >= tiles)
                break;

            var tile = _rmcMap.SnapToGrid(coords.Offset(offset));
            if (!SpawnSweepFire(tile, intensity, burnDuration, lifetime, chain))
                continue;

            spawned++;
        }
    }

    private bool SpawnSweepFire(
        EntityCoordinates coords,
        int intensity,
        int burnDuration,
        TimeSpan lifetime,
        Entity<CollideChainComponent> chain)
    {
        if (!CanIgniteTile(coords))
            return false;

        var tier = CMUFuelProfileSystem.TierFor(intensity);
        var color = CMUFuelProfileSystem.TierColor(tier);
        var fire = Spawn("RMCTileFireHeatSweep", coords);

        var ignite = EnsureComp<RMCIgniteOnCollideComponent>(fire);
        ignite.Intensity = intensity;
        ignite.Duration = burnDuration;
        ignite.MaxStacks = CMUFuelProfileSystem.TierMaxStacks(tier, ignite.MaxStacks);
        ignite.BurnColor = color;
        Dirty(fire, ignite);

        var damage = EnsureComp<DamageOnCollideComponent>(fire);
        damage.Damage.DamageDict["Heat"] = intensity * 0.5f;
        damage.IgnoreResistances = true;
        _onCollide.SetChain((fire, damage), chain.Owner);
        Dirty(fire, damage);

        var tileFire = EnsureComp<TileFireComponent>(fire);
        tileFire.SpawnedAt = _timing.CurTime;
        tileFire.Duration = lifetime;
        Dirty(fire, tileFire);

        var tierComp = EnsureComp<CMUFireTierComponent>(fire);
        tierComp.Tier = tier;
        tierComp.Color = color;
        Dirty(fire, tierComp);

        return true;
    }

    private IEnumerable<Vector2> GetFireSweepOffsets(Vector2 forward)
    {
        // C pattern relative to the defender (facing north), ordered so the front row lights first.
        Vector2[] offsets =
        [
            new(-1, 3), new(0, 3), new(1, 3),
            new(0, 2), new(-1, 2), new(1, 2), new(-2, 2), new(2, 2),
            new(0, 1), new(-1, 1), new(1, 1), new(-2, 1), new(2, 1),
            new(-2, 0), new(-1, 0), new(1, 0), new(2, 0),
        ];

        foreach (var offset in offsets)
            yield return RotateOffset(offset, forward);
    }

    private static Vector2 RotateOffset(Vector2 offset, Vector2 forward)
    {
        if (forward == new Vector2(0, 1))
            return offset;
        if (forward == new Vector2(1, 0))
            return new Vector2(offset.Y, -offset.X);
        if (forward == new Vector2(0, -1))
            return new Vector2(-offset.X, -offset.Y);
        return new Vector2(-offset.Y, offset.X);
    }

    private Vector2 GetCardinalDirection(MapCoordinates origin, MapCoordinates target, EntityUid xeno)
    {
        var delta = target.Position - origin.Position;
        if (delta.LengthSquared() > 0.001f)
        {
            return MathF.Abs(delta.X) >= MathF.Abs(delta.Y)
                ? new Vector2(MathF.Sign(delta.X), 0)
                : new Vector2(0, MathF.Sign(delta.Y));
        }

        return _transform.GetWorldRotation(xeno).GetCardinalDir().ToVec();
    }

    private Vector2 GetDashDirection(MapCoordinates origin, MapCoordinates target, EntityUid xeno)
    {
        var delta = target.Position - origin.Position;
        if (delta.LengthSquared() > 0.001f)
            return delta.Normalized();

        return _transform.GetWorldRotation(xeno).ToVec();
    }

    private bool CanIgniteTile(EntityCoordinates coords)
    {
        if (!_rmcMap.TryGetTileDef(coords, out var tile) ||
            tile.ID == ContentTileDefinition.SpaceID)
        {
            return false;
        }

        if (_rmcMap.HasAnchoredEntityEnumerator<BlockTileFireComponent>(coords))
            return false;

        if (_rmcMap.TileHasAnyTag(coords, "Wall", "Structure"))
            return false;

        return !_rmcMap.IsTileBlocked(coords);
    }

    private static float HeatFraction(XenoHeatshieldComponent heatshield)
    {
        if (heatshield.MaxHeat <= 0)
            return 0;

        return Math.Clamp(heatshield.Heat / heatshield.MaxHeat, 0f, 1f);
    }

    private void UpdateHeatAura(Entity<XenoHeatshieldComponent> xeno)
    {
        var tier = 0;
        if (xeno.Comp.Heat >= xeno.Comp.MaxHeat)
            tier = 2;
        else if (xeno.Comp.Heat >= xeno.Comp.MaxHeat * xeno.Comp.AuraWarningFraction)
            tier = 1;

        if (tier == xeno.Comp.AuraTier)
            return;

        xeno.Comp.AuraTier = tier;
        if (tier == 0)
        {
            RemCompDeferred<AuraComponent>(xeno);
            return;
        }

        var color = tier == 2 ? xeno.Comp.OverheatAuraColor : xeno.Comp.WarningAuraColor;
        _aura.GiveAura(xeno, color, null, xeno.Comp.AuraOutlineWidth);
    }

    #endregion

    #region Legacy heatshield abilities

    private void OnVomitBileAction(Entity<XenoHeatshieldComponent> xeno, ref XenoVomitBileActionEvent args)
    {
        if (args.Handled)
            return;

        if (args.Entity is { } entity &&
            _hive.FromSameHive(xeno.Owner, entity) &&
            TryUseBileOnEntity(xeno, entity, ref args))
        {
            return;
        }

        // CMU14: a selected enemy takes priority over fire on the ground beneath it.
        if (args.Entity is { } hostile && HasComp<FlammableComponent>(hostile) &&
            CanUseBileOnEntity(xeno, hostile) && TryUseBileSpray(xeno, args.Target, ref args))
        {
            return;
        }

        if (TryExtinguishTileFire(xeno, args.Target, ref args))
            return;

        if (args.Entity is { } sameHive && _hive.FromSameHive(xeno.Owner, sameHive))
        {
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-vomit-bile-no-fire"), sameHive, xeno);
            return;
        }

        if (TryUseBileSpray(xeno, args.Target, ref args))
            return;

        _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-vomit-bile-no-target"), xeno, xeno);
    }

    private bool TryUseBileOnEntity(Entity<XenoHeatshieldComponent> xeno, EntityUid target, ref XenoVomitBileActionEvent args)
    {
        if (!CanUseBileOnEntity(xeno, target))
            return false;

        if (!_rmcActions.TryUseAction(args))
            return true;

        args.Handled = true;
        ApplyBileToEntity(xeno, target);
        return true;
    }

    // CMU14: include the selected enemy and extend the existing three-wide spray to three rows.
    private bool TryUseBileSpray(Entity<XenoHeatshieldComponent> xeno, EntityCoordinates target, ref XenoVomitBileActionEvent args)
    {
        _bileSprayTargets.Clear();
        _bileSprayTiles.Clear();

        if (args.Entity is { } selected && HasComp<FlammableComponent>(selected) &&
            CanUseBileOnEntity(xeno, selected))
        {
            _bileSprayTargets.Add(selected);
        }

        var xenoCoords = _transform.GetMoverCoordinates(xeno);
        if (TryGetBileSprayVectors(xenoCoords, target, out var forward, out var side))
        {
            for (var distance = 1; distance <= BileSprayLength; distance++)
            {
                var center = _rmcMap.SnapToGrid(xenoCoords.Offset(forward * distance));
                _bileSprayTiles.Add(center.Offset(-side));
                _bileSprayTiles.Add(center);
                _bileSprayTiles.Add(center.Offset(side));
            }

            foreach (var tile in _bileSprayTiles)
                AddBileSprayTargets(xeno, tile);
        }

        if (_bileSprayTargets.Count == 0)
            return false;

        if (!_rmcActions.TryUseAction(args))
            return true;

        args.Handled = true;
        if (_flammable.IsOnFire((xeno.Owner, null)))
        {
            _audio.PlayPredicted(FireSpewSound, xeno, xeno);
            foreach (var tile in _bileSprayTiles)
                SpawnAtPosition(FireSpewEffectPrototype, tile);
        }

        foreach (var bileTarget in _bileSprayTargets)
        {
            if (CanUseBileOnEntity(xeno, bileTarget))
                ApplyBileToEntity(xeno, bileTarget);
        }

        return true;
    }

    private void AddBileSprayTargets(Entity<XenoHeatshieldComponent> xeno, EntityCoordinates coordinates)
    {
        _nearbyFlammables.Clear();
        _entityLookup.GetEntitiesInRange(coordinates, BileSprayTileRadius, _nearbyFlammables);

        foreach (var flammable in _nearbyFlammables)
        {
            if (CanUseBileOnEntity(xeno, flammable.Owner))
                _bileSprayTargets.Add(flammable.Owner);
        }
    }

    private bool CanUseBileOnEntity(Entity<XenoHeatshieldComponent> xeno, EntityUid target)
    {
        if (target == xeno.Owner || TerminatingOrDeleted(target))
            return false;

        if (_hive.FromSameHive(xeno.Owner, target))
            return _flammable.IsOnFire((target, null));

        return _xeno.CanAbilityAttackTarget(xeno, target);
    }

    private void ApplyBileToEntity(Entity<XenoHeatshieldComponent> xeno, EntityUid target)
    {
        if (_hive.FromSameHive(xeno.Owner, target))
        {
            _flammable.Extinguish((target, null));
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-vomit-bile-extinguish"), target, xeno);
            return;
        }

        if (_flammable.IsOnFire((xeno.Owner, null)))
            _flammable.Ignite((target, null), 4, 8, 16);
        else
            _flammable.AdjustStacks((target, null), 4);

        _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-vomit-bile-hostile"), target, xeno);
    }

    private bool TryExtinguishTileFire(Entity<XenoHeatshieldComponent> xeno, EntityCoordinates target, ref XenoVomitBileActionEvent args)
    {
        if (!_rmcMap.HasAnchoredEntityEnumerator<TileFireComponent>(target, out var fire))
            return false;

        if (!_rmcActions.TryUseAction(args))
            return true;

        args.Handled = true;
        QueueDel(fire.Owner);
        _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-vomit-bile-tile"), fire.Owner, xeno);
        return true;
    }

    private bool TryGetBileSprayVectors(
        EntityCoordinates xenoCoords,
        EntityCoordinates target,
        out Vector2 forward,
        out Vector2 side)
    {
        forward = default;
        side = default;

        var from = _transform.ToMapCoordinates(xenoCoords);
        var to = _transform.ToMapCoordinates(target);
        if (from.MapId != to.MapId)
            return false;

        var delta = to.Position - from.Position;
        if (delta.LengthSquared() == 0)
            return false;

        forward = Math.Abs(delta.X) >= Math.Abs(delta.Y)
            ? new Vector2(Math.Sign(delta.X), 0)
            : new Vector2(0, Math.Sign(delta.Y));
        side = new Vector2(-forward.Y, forward.X);

        return forward != Vector2.Zero;
    }

    private void OnSelfImmolateAction(Entity<XenoHeatshieldComponent> xeno, ref XenoSelfImmolateActionEvent args)
    {
        if (args.Handled || !_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        _flammable.AdjustStacks((xeno.Owner, null), 8);

        if (_flammable.IsOnFire((xeno.Owner, null)))
        {
            _flammable.Ignite((xeno.Owner, null), 4, 12, 24, false);
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-self-immolate"), xeno, xeno);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, xeno.Owner, TimeSpan.FromSeconds(1.5), new XenoSelfImmolateDoAfterEvent(), xeno.Owner)
        {
            BreakOnMove = true,
            DuplicateCondition = DuplicateConditions.SameEvent,
        };

        _doAfter.TryStartDoAfter(doAfter);
        _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-self-immolate"), xeno, xeno);
    }

    private void OnSelfImmolateDoAfter(Entity<XenoHeatshieldComponent> xeno, ref XenoSelfImmolateDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;
        _flammable.Ignite((xeno.Owner, null), 4, 12, 24, false);
    }

    private void OnThermoregulationAction(Entity<XenoHeatshieldComponent> xeno, ref XenoThermoregulationActionEvent args)
    {
        if (args.Handled)
            return;

        if (!_flammable.IsOnFire((xeno.Owner, null)))
        {
            _popup.PopupEntity(Loc.GetString("cm-xeno-heatshield-thermoregulation-not-burning"), xeno, xeno);
            return;
        }

        if (!_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        var buff = EnsureComp<XenoThermoregulatingComponent>(xeno);
        buff.ExpiresAt = _timing.CurTime + TimeSpan.FromSeconds(5);
        Dirty(xeno.Owner, buff);
        _speed.RefreshMovementSpeedModifiers((xeno.Owner, null));
    }

    private void OnThermoregulatingRefreshSpeed(Entity<XenoThermoregulatingComponent> xeno, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(xeno.Comp.SpeedMultiplier, xeno.Comp.SpeedMultiplier);
    }

    private void OnThermoregulatingGetMeleeAttackRate(Entity<XenoThermoregulatingComponent> xeno, ref GetMeleeAttackRateEvent args)
    {
        args.Rate *= xeno.Comp.AttackRateMultiplier;
    }

    #endregion
}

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
using Content.Shared._RMC14.Xenonids.Charge;
using Content.Shared._RMC14.Xenonids.Crest;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared.Actions;
using Content.Shared.Interaction;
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
using Content.Shared.Popups;
using Content.Shared.Rounding;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Shared._RMC14.Xenonids.Heatshield;

public sealed partial class XenoHeatshieldSystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private AlertsSystem _alerts = default!;
    [Dependency] private CMArmorSystem _armor = default!;
    [Dependency] private SharedAuraSystem _aura = default!;
    [Dependency] private XenoCrestSystem _crest = default!;
    [Dependency] private XenoChargeSystem _charge = default!;
    [Dependency] private SharedInteractionSystem _sweepInteraction = default!;
    [Dependency] private SharedOnCollideSystem _onCollide = default!;
    [Dependency] private RMCSlowSystem _slow = default!;

    private readonly HashSet<Entity<TileFireComponent>> _nearbyTileFires = new();

    private void InitializeCMUHeatshield()
    {
        SubscribeLocalEvent<XenoHeatshieldComponent, MapInitEvent>(OnHeatshieldMapInit);
        SubscribeLocalEvent<XenoHeatshieldComponent, ComponentRemove>(OnHeatshieldRemove);
        SubscribeLocalEvent<XenoHeatshieldComponent, DamageChangedEvent>(OnHeatshieldDamageChanged);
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
    }

    /// <summary>
    /// Runs after the upstream Heatshield fire-resist pass. Overheating removes that resistance, and
    /// absorbing adds its own damage reduction on top.
    /// </summary>
    private void ApplyCMUHeatshieldDamageModifiers(Entity<XenoHeatshieldComponent> xeno, ref DamageModifyAfterResistEvent args)
    {
        var absorbReduction = 0f;
        if (xeno.Comp.Absorbing)
        {
            var t = HeatFraction(xeno.Comp);
            absorbReduction = xeno.Comp.AbsorbReductionBase +
                              (xeno.Comp.AbsorbReductionAtMax - xeno.Comp.AbsorbReductionBase) * t;
        }

        var overheatMultiplier = xeno.Comp.Overheated && xeno.Comp.FireDamageMultiplier > 0f
            ? 1f / xeno.Comp.FireDamageMultiplier
            : 1f;

        foreach (var type in args.Damage.DamageDict.Keys.ToArray())
        {
            if (type == "Heat")
                args.Damage.DamageDict[type] *= overheatMultiplier;

            if (absorbReduction > 0f)
                args.Damage.DamageDict[type] *= 1f - absorbReduction;
        }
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
        _popup.PopupEntity(Loc.GetString("cmu-xeno-heatshield-absorbing-cant-use"), args.User, args.User, PopupType.SmallCaution);
    }

    private void OnHeatshieldMobStateChanged(Entity<XenoHeatshieldComponent> xeno, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Critical && args.NewMobState != MobState.Dead)
            return;

        // Losing the shield on crit also drops the crest, absorption and its damage reduction.
        SetAbsorbing(xeno, false);
    }
    #endregion

    #region Heat tick

    private void UpdateCMUHeatshield(float frameTime)
    {
        var time = _timing.CurTime;
        UpdateFuelJumpTrail();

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
    }

    private void UpdateFuelJumpTrail()
    {
        var fuelJumpQuery = EntityQueryEnumerator<XenoChargingComponent, XenoHeatshieldComponent>();
        while (fuelJumpQuery.MoveNext(out var uid, out _, out var heatshield))
        {
            var tile = _rmcMap.SnapToGrid(_transform.GetMoverCoordinates(uid));
            if (_rmcMap.HasAnchoredEntityEnumerator<TileFireComponent>(tile))
                continue;

            SpawnTrailFire(tile, (uid, heatshield));
        }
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
            _popup.PopupEntity(Loc.GetString("cmu-xeno-heatshield-overheat"), xeno, xeno, PopupType.LargeCaution);
            _popup.PopupEntity(Loc.GetString("cmu-xeno-heatshield-armor-melts"), xeno, xeno, PopupType.LargeCaution);
        }

        if (xeno.Comp.Overheated && time >= xeno.Comp.OverheatDecayAt)
            xeno.Comp.Heat -= xeno.Comp.OverheatHeatDecayPerSecond;

        xeno.Comp.Heat = Math.Clamp(xeno.Comp.Heat, 0, xeno.Comp.MaxHeat);

        if (!xeno.Comp.HeatWarningShown && xeno.Comp.Heat >= xeno.Comp.OverheatWarningThreshold)
        {
            xeno.Comp.HeatWarningShown = true;
            _popup.PopupEntity(Loc.GetString("cmu-xeno-heatshield-too-hot"), xeno, xeno, PopupType.SmallCaution);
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
            _popup.PopupEntity(Loc.GetString("cmu-xeno-heatshield-recovered"), xeno, xeno);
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
                ? "cmu-xeno-heatshield-absorb-on"
                : "cmu-xeno-heatshield-absorb-off"),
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
            _popup.PopupEntity(Loc.GetString("cmu-xeno-heatshield-not-enough-heat"), xeno, xeno);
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

        GrantDashFireImmunity(xeno);

        if (!TryComp<XenoChargeComponent>(xeno, out var charge))
            return;

        var coords = _transform.GetMoverCoordinates(xeno);
        if (_net.IsServer)
            SpawnTrailFire(coords, xeno);

        _charge.TryStartCharge((xeno, charge), GetCoordinates(args.Coordinates));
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
            _popup.PopupEntity(Loc.GetString("cmu-xeno-heatshield-not-enough-heat"), xeno, xeno);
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
            if (!_sweepInteraction.InRangeUnobstructed(xeno.Owner, tile, 4f) ||
                !SpawnSweepFire(tile, intensity, burnDuration, lifetime, chain))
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
        var fire = Spawn("CMUTileFireHeatSweep", coords);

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
}

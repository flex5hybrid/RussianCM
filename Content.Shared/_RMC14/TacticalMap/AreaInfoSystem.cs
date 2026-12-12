using Content.Shared.CMU14.Radio; // CMU14: issued portable radios can be clipped.
using Content.Shared.CMU14.ZLevels.Ordnance;
// CMU14: use actual z-network membership for the physical roof readout.
// using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.CCVar;
using Content.Shared.Alert;
using Content.Shared.Coordinates;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Profiling;
using Robust.Shared.Timing;
using Content.Shared.Timing;

namespace Content.Shared._RMC14.TacticalMap;

public sealed partial class AreaInfoSystem : EntitySystem
{
    [Dependency] private CMUVoiceRadioSystem _portableRadio = default!; // CMU14
    [Dependency] private AlertsSystem _alerts = default!;
    [Dependency] private InventorySystem _inv = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private AreaSystem _area = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IConfigurationManager _config = default!;
    // [Dependency] private IEntityManager _entityManager = default!; // CMU14: AreaSystem owns roof queries.
    [Dependency] private CMUTopDownOrdnanceSystem _topDownOrdnance = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ProfManager _prof = default!;

    private readonly Queue<Entity<AreaInfoComponent>> _marineAlertCopyQueue = new();
    private readonly DeadlineQueue<Entity<AreaInfoComponent>> _refreshDeadlines = new();

    private TimeSpan _maxProcessTime;

    public override void Initialize()
    {
        SubscribeLocalEvent<GrantAreaInfoComponent, GotEquippedEvent>(OnGotEquipped);
        SubscribeLocalEvent<GrantAreaInfoComponent, GotUnequippedEvent>(OnGotUnequipped);
        SubscribeLocalEvent<GrantAreaInfoComponent, CMUVoiceRadioMountEvent>(OnPortableRadioMount); // CMU14
        SubscribeLocalEvent<AreaInfoComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<AreaInfoComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<AreaInfoComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<AreaInfoComponent, ComponentRemove>(OnRemove);
        SubscribeLocalEvent<AreaInfoComponent, EntityPausedEvent>(OnPaused);
        SubscribeLocalEvent<AreaInfoComponent, EntityUnpausedEvent>(OnUnpaused);
        SubscribeLocalEvent<AreaInfoComponent, MoveEvent>(OnMoveEvent);

        Subs.CVar(_config, RMCCVars.RMCMaxTacmapAlertProcessTimeMilliseconds, v => _maxProcessTime = TimeSpan.FromMilliseconds(v), true);
    }

    private void OnGotEquipped(Entity<GrantAreaInfoComponent> ent, ref GotEquippedEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if ((ent.Comp.Slots & args.SlotFlags) == 0)
            return;

        EnsureComp<AreaInfoComponent>(args.EquipTarget);
    }

    // CMU14: preserve the issued equipment feature when the radio is moved to armor.
    private void OnPortableRadioMount(Entity<GrantAreaInfoComponent> ent, ref CMUVoiceRadioMountEvent change)
    {
        if (change.Mounted)
            EnsureComp<AreaInfoComponent>(change.Wearer);
        else if (!_inv.TryGetInventoryEntity<GrantAreaInfoComponent>(change.Wearer, out _)
            && !_portableRadio.HasMountedFeature<GrantAreaInfoComponent>(change.Wearer))
            RemCompDeferred<AreaInfoComponent>(change.Wearer);
    }

    private void OnGotUnequipped(Entity<GrantAreaInfoComponent> ent, ref GotUnequippedEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if ((ent.Comp.Slots & args.SlotFlags) == 0)
            return;
        if (!_inv.TryGetInventoryEntity<GrantAreaInfoComponent>(args.EquipTarget, out _)
            && !_portableRadio.HasMountedFeature<GrantAreaInfoComponent>(args.EquipTarget)) // CMU14
            RemCompDeferred<AreaInfoComponent>(args.EquipTarget);
    }
    private void OnMapInit(Entity<AreaInfoComponent> ent, ref MapInitEvent args)
    {
        UpdateAreaInfoAlert(ent, false);
    }

    private void OnStartup(Entity<AreaInfoComponent> ent, ref ComponentStartup args)
    {
        ScheduleRefresh(ent);
    }

    private void OnShutdown(Entity<AreaInfoComponent> ent, ref ComponentShutdown args)
    {
        _refreshDeadlines.Remove(ent);
    }

    private void OnPaused(Entity<AreaInfoComponent> ent, ref EntityPausedEvent args)
    {
        _refreshDeadlines.Remove(ent);
    }

    private void OnUnpaused(Entity<AreaInfoComponent> ent, ref EntityUnpausedEvent args)
    {
        // This deadline was not pause-offset by the old polling loop. Overdue alerts
        // remain eligible immediately on unpause, without scheduling paused entities.
        ScheduleRefresh(ent);
    }

    /// <summary>
    /// Changes the next periodic refresh without scanning all area-info components.
    /// Like the original deadline field, this does not cancel a refresh already queued.
    /// </summary>
    public void SetNextUpdateTime(Entity<AreaInfoComponent> ent, TimeSpan deadline)
    {
        if (_net.IsClient || ent.Comp.Deleted)
            return;

        ent.Comp.NextUpdateTime = deadline;
        ScheduleRefresh(ent);
    }

    private void ScheduleRefresh(Entity<AreaInfoComponent> ent)
    {
        if (_net.IsServer && !ent.Comp.Deleted && !Paused(ent))
            _refreshDeadlines.Schedule(ent, ent.Comp.NextUpdateTime);
    }

    private void OnRemove(Entity<AreaInfoComponent> ent, ref ComponentRemove args)
    {
        _alerts.ClearAlert((ent.Owner, null), ent.Comp.Alert);
    }

    private void OnMoveEvent(Entity<AreaInfoComponent> ent, ref MoveEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if (_prof.IsEnabled)
        {
            using var profile = _prof.Group("AreaInfoSystem.OnMoveEvent");
            UpdateAreaInfoAlert(ent, true);
            return;
        }

        // update the alert when they move to a new area
        UpdateAreaInfoAlert(ent, true);
    }

    private void UpdateAreaInfoAlert(Entity<AreaInfoComponent> ent, bool checkMove)
    {
        if (_prof.IsEnabled)
        {
            using var profile = _prof.Group("AreaInfoSystem.UpdateAlert");
            UpdateAreaInfoAlertCore(ent, checkMove);
            return;
        }

        UpdateAreaInfoAlertCore(ent, checkMove);
    }

    private void UpdateAreaInfoAlertCore(Entity<AreaInfoComponent> ent, bool checkMove)
    {
        if (GetAreaInfo(ent, checkMove) is not { areaName: var areaName, ceilingLevel: var ceilingLevel, restrictions: var restrictions })
            return;

        var presentation = (areaName, ceilingLevel, restrictions);
        if (ent.Comp.LastPresentation != presentation || ent.Comp.LastMessage == null)
        {
            ent.Comp.LastPresentation = presentation;
            ent.Comp.LastMessage = Loc.GetString("rmc-area-info",
                ("area", areaName), ("ceilingLevel", ceilingLevel), ("restrictions", restrictions));
        }

        _alerts.ShowAlert((ent.Owner, null), ent.Comp.Alert,
            severity: ceilingLevel, dynamicMessage: ent.Comp.LastMessage);
    }

    private (string areaName, short ceilingLevel, string restrictions)? GetAreaInfo(Entity<AreaInfoComponent> ent, bool checkMove)
    {
        if (!_prof.IsEnabled)
            return GetAreaInfoCore(ent, checkMove);

        using var profile = _prof.Group("AreaInfoSystem.GetAreaInfo");
        return GetAreaInfoCore(ent, checkMove);
    }

    private (string areaName, short ceilingLevel, string restrictions)? GetAreaInfoCore(Entity<AreaInfoComponent> ent, bool checkMove)
    {
        var time = _timing.CurTime;
        if (checkMove)
        {
            if (!AreaInfoUpdateThrottle.ShouldUpdate(time, ent.Comp.LastMoveUpdate, ent.Comp.LastMoveInterval))
                return null;

            ent.Comp.LastMoveUpdate = time;
        }

        var coordinates = ent.Owner.ToCoordinates();
        // cmu edit start: nothing to report in nullspace (an entity being deleted or not yet placed).
        if (TerminatingOrDeleted(ent) || Transform(ent).MapUid == null)
            return null;
        // cmu edit end
        // cmu edit start: an unknown area still reports what can be used or hit here; the gates read the
        // level stack and runtime protections, which do not need an area. Area-only rules default to open.
        // if (!_area.TryGetArea(coordinates, out var area, out var areaProto))
        //     return (Loc.GetString("rmc-tacmap-alert-no-area"), 0, string.Empty);
        var hasArea = _area.TryGetArea(coordinates, out var area, out var areaProto);
        var areaName = hasArea ? areaProto!.Name : Loc.GetString("rmc-tacmap-alert-no-area");
        var noTunnel = hasArea && area!.Value.Comp.NoTunnel;
        var unweedable = hasArea && area!.Value.Comp.Unweedable;
        var resinAllowed = !hasArea || area!.Value.Comp.ResinAllowed;
        // cmu edit end

        short ceilingLevel = 0;
        short severityToUse = 0;
        var mapCoordinates = _transform.ToMapCoordinates(coordinates);
        var canOrbitalBombard = _topDownOrdnance.TryResolveImpactColumn(
            mapCoordinates,
            CMUTopDownOrdnanceKind.OrbitalBombardment,
            out var orbitalBombardment);
        var canMortarFire = _topDownOrdnance.TryResolveImpactColumn(
            mapCoordinates,
            CMUTopDownOrdnanceKind.Mortar,
            out var mortarFire);

        // CMU14 Roofing Begin: share one live roof pass across local permission checks.
        var roofing = GetRoofingInfo(coordinates);
        var hasHiveCoreProtection = roofing.HiveCore;
        var hasPylonProtection = roofing.Pylon;
        // CMU14: the gates carry the derived ceiling tier; the authored flags alone misreport under a derived roof.
        // var permissions = area.Value.Comp;
        // var canCAS = permissions.CAS && !roofing.BlocksCAS;
        // cmu edit start: on z-network maps CAS under a roof it can destroy strikes that roof; indestructible
        // roofs, hive cores and pylons refuse it. Lasing follows the same rule there.
        // var canCAS = _area.CanCAS(coordinates);
        var onZNetwork = _area.CMUIsOnZNetwork(coordinates, out _);
        var canCAS = onZNetwork ? _area.CMUCanCASTarget(coordinates) : _area.CanCAS(coordinates);
        // cmu edit end
        var canSupplyDrop = _area.CanSupplyDrop(mapCoordinates);
        // var canMortarPlacement = permissions.MortarPlacement && !roofing.BlocksMortarPlacement;
        var canMortarPlacement = _area.CanMortarPlacement(coordinates);
        // var canLase = permissions.Lasing && !roofing.BlocksLase;
        // cmu edit start
        // var canLase = _area.CanLase(coordinates);
        var canLase = onZNetwork ? canCAS : _area.CanLase(coordinates);
        // cmu edit end
        // var canMedevac = permissions.Medevac && !roofing.BlocksMedevac;
        var canMedevac = _area.CanMedevac(coordinates);
        // var canParadrop = permissions.Paradropping && !roofing.BlocksParadrop;
        var canParadrop = _area.CanParadrop(coordinates);
        // CMU14 End

        // Determine ceiling level based on effective protection (including roofing entities)
        // Note: severityToUse is offset by +1 because roofnull is at index 0 (for "no area" case)
        if (!canOrbitalBombard)
        {
            ceilingLevel = 4;
            severityToUse = hasHiveCoreProtection ? (short)7 : (short)5;
        }
        else if (!canCAS)
        {
            ceilingLevel = 3;
            severityToUse = hasPylonProtection ? (short)6 : (short)4;
        }
        else if (!canSupplyDrop || !canMortarFire)
        {
            ceilingLevel = 2;
            severityToUse = (short)3;
        }
        // CMU14: reuse the effective permission checks above.
        // else if (!canMortarPlacement || !canLase || !_area.CanMedevac(coordinates) || !_area.CanParadrop(coordinates))
        else if (!canMortarPlacement || !canLase || !canMedevac || !canParadrop)
        {
            ceilingLevel = 1;
            severityToUse = (short)2;
        }
        else
        {
            ceilingLevel = 0;
            severityToUse = (short)1;
        }

        // CMU14 Begin: physical ceilings can collapse independently of an area's support restrictions.
        // CMU14: use the same physical column as CAS. A painted area can outlive its roof.
        // bool? openToSky = HasComp<CMUZLevelMapComponent>(_transform.GetMap(ent.Owner))
        //     ? _topDownOrdnance.IsOpenToSky(mapCoordinates) && !_area.CMUHasAuthoredRoof(coordinates)
        bool? openToSky = onZNetwork
            ? _topDownOrdnance.IsOpenToSky(mapCoordinates)
            : null;
        // if (openToSky == true)
        //     severityToUse = 1;
        // else if (openToSky == false && ceilingLevel == 0)
        if (openToSky == false && ceilingLevel == 0)
            severityToUse = 2;
        // CMU14 End

        // Read permissions every time, but only rebuild text when its inputs change.
        var restrictionState = new AreaInfoRestrictionState(
            ceilingLevel, hasHiveCoreProtection, hasPylonProtection,
            canOrbitalBombard, orbitalBombardment is { Redirected: true }, canCAS, canSupplyDrop,
            canMortarFire, mortarFire is { Redirected: true }, canMortarPlacement, canLase,
            // CMU14: area.Value.Comp.Medevac, area.Value.Comp.Paradropping, area.Value.Comp.NoTunnel,
            // cmu edit start
            // canMedevac, canParadrop, area.Value.Comp.NoTunnel,
            // area.Value.Comp.Unweedable, area.Value.Comp.ResinAllowed, openToSky); // CMU14
            canMedevac, canParadrop, noTunnel, unweedable, resinAllowed, openToSky);
            // cmu edit end
        if (ent.Comp.LastRestrictionState == restrictionState && ent.Comp.LastRestrictionText is { } cachedRestrictions)
            // cmu edit start
            // return (areaProto.Name, severityToUse, cachedRestrictions);
            return (areaName, severityToUse, cachedRestrictions);
            // cmu edit end

        // Build the restrictions string with clean formatting
        var allowedActions = new List<string>();
        var restrictedActions = new List<string>();

        if (canOrbitalBombard)
            allowedActions.Add(GetOrdnanceActionLabel("Orbital Strike", orbitalBombardment));
        else
            restrictedActions.Add("Orbital Strike");

        // cmu edit start: say when CAS would hit the roof above rather than this spot.
        // if (canCAS)
        //     allowedActions.Add("Close Air Support");
        if (canCAS)
            // CMU14: the roof stops ordinary rounds. Some current munitions have a penetration exception.
            // allowedActions.Add(openToSky == false ? "Close Air Support (hits roof above)" : "Close Air Support");
            allowedActions.Add(openToSky == false ? Loc.GetString("cmu-area-cas-roof-impact") : "Close Air Support");
        // cmu edit end
        else
            restrictedActions.Add(Loc.GetString(hasHiveCoreProtection ? "cmu-cas-blocked-core" :
                hasPylonProtection ? "cmu-cas-blocked-pylon" : "cmu-cas-blocked-cover")); // CMU14

        if (canSupplyDrop)
            allowedActions.Add("Supply Drops");
        else
            restrictedActions.Add("Supply Drops");

        if (canMortarFire)
            allowedActions.Add(GetOrdnanceActionLabel("Mortar Fire", mortarFire));
        else
            restrictedActions.Add("Mortar Fire");

        if (canMortarPlacement)
            allowedActions.Add("Mortar Placement");
        else
            restrictedActions.Add("Mortar Placement");

        if (canLase)
            allowedActions.Add("Laser Designation");
        else
            restrictedActions.Add("Laser Designation");

        // CMU14: if (area.Value.Comp.Medevac)
        if (canMedevac)
            allowedActions.Add("Casualty Evacuation");
        else
            restrictedActions.Add("Casualty Evacuation");

        // CMU14: if (area.Value.Comp.Paradropping)
        if (canParadrop)
            allowedActions.Add("Paradropping");
        else
            restrictedActions.Add("Paradropping");

        // Add special restrictions
        // cmu edit start
        // if (area.Value.Comp.NoTunnel)
        if (noTunnel)
            restrictedActions.Add("Tunneling");
        // if (area.Value.Comp.Unweedable)
        if (unweedable)
            restrictedActions.Add("Weed Placement");
        // else if (!area.Value.Comp.ResinAllowed)
        else if (!resinAllowed)
        // cmu edit end
            restrictedActions.Add("Resin Structures");

        var protectionSource = "";
        if (hasHiveCoreProtection)
            protectionSource = "\nProtection: Hive Core";
        else if (hasPylonProtection)
            protectionSource = "\nProtection: Hive Pylon";

        // CMU14 Begin: describe actual cover separately from unchanged area permissions.
        var restrictionsStr = openToSky is { } open
            ? "\n" + Loc.GetString(open ? "cmu-area-roof-open" : "cmu-area-roof-covered") +
              "\n" + Loc.GetString("cmu-area-protection-level", ("level", ceilingLevel)) + protectionSource
            : $"\nCeiling level: {ceilingLevel}{protectionSource}";
        // CMU14 End

        if (allowedActions.Count > 0)
        {
            restrictionsStr += "\n\nAllowed:";
            restrictionsStr += "\n• " + string.Join("\n• ", allowedActions);
        }

        if (restrictedActions.Count > 0)
        {
            restrictionsStr += "\n\nBlocked:";
            restrictionsStr += "\n• " + string.Join("\n• ", restrictedActions);
        }

        ent.Comp.LastRestrictionState = restrictionState;
        ent.Comp.LastRestrictionText = restrictionsStr;
        // cmu edit start
        // return (areaProto.Name, severityToUse, restrictionsStr);
        return (areaName, severityToUse, restrictionsStr);
        // cmu edit end
    }

    private static string GetOrdnanceActionLabel(string label, CMUTopDownOrdnanceResult? result)
    {
        // cmu edit start: a redirected strike lands on a higher level, so say so plainly.
        // return result is { Redirected: true }
        //     ? $"{label} (top-down)"
        //     : label;
        return result is { Redirected: true }
            ? $"{label} (hits roof above)"
            : label;
        // cmu edit end
    }

    // CMU14 method: retain roof-scan diagnostics for the combined permission pass.
    private CMUAreaInfoRoofing GetRoofingInfo(EntityCoordinates coordinates)
    {
        var roofing = _area.CMUGetAreaInfoRoofing(coordinates);
        if (_prof.IsEnabled)
        {
            _prof.WriteValue("AreaInfoSystem Roofing Entities Scanned", roofing.EntitiesScanned);
            _prof.WriteValue("AreaInfoSystem Roofing Predicate Matches", roofing.ProtectionCandidates);
        }
        return roofing;
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var time = _timing.CurTime;
        if (_marineAlertCopyQueue.Count > 0)
        {
            var budget = new TimeSliceBudget(_maxProcessTime, 128);
            while (_marineAlertCopyQueue.Count > 0)
            {
                if (!budget.TryConsume())
                    return;

                var ent = _marineAlertCopyQueue.Dequeue();
                if (TerminatingOrDeleted(ent) || ent.Comp.Deleted)
                    continue;

                UpdateAreaInfoAlert(ent, false);
            }
        }

        // Discover the entire due wave before rescheduling. Zero/negative intervals
        // must not repeatedly enqueue the same component during this update.
        while (_refreshDeadlines.TryTakeDue(time, out var ent))
        {
            if (ent.Comp.Deleted || TerminatingOrDeleted(ent) || Paused(ent))
                continue;

            _marineAlertCopyQueue.Enqueue(ent);
        }

        // The preceding wave is empty here. Preserve the existing next-tick refresh
        // and deadline-at-enqueue behavior, including when a wave spans many ticks.
        foreach (var ent in _marineAlertCopyQueue)
            SetNextUpdateTime(ent, time + ent.Comp.UpdateInterval);
    }

    public override void Shutdown()
    {
        _refreshDeadlines.Clear();
        _marineAlertCopyQueue.Clear();
        base.Shutdown();
    }
}

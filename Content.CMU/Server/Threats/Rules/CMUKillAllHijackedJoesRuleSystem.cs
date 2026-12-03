using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.RoundStatistics;
using Content.Server.CMU14.Threats.Shuttle;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.Shuttles.Components;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Rules;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe.Hijack;
using Content.Shared.CMU14.Threats.Rules;
using Content.Shared.CMU14.Dropship.MultiDeck;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;

namespace Content.Server.CMU14.Threats.Rules;

/// <summary>
/// The colony wins against a Working Joes shipment once enough threat units (<see cref="CMUJoeThreatUnitComponent"/>)
/// are dead, deleted or off the planet; a unit left aboard the departed ship counts as eliminated. Unlike the other
/// kill rules this one does not drop synthetics: every unit is one. A cured unit leaves the count. Re-checked on a
/// unit's death, on a unit leaving (owner of its <c>ComponentRemove</c>), and every 5 s, because gibs and deletes
/// never pass through Dead.
/// </summary>
public sealed partial class CMUKillAllHijackedJoesRuleSystem : GameRuleSystem<CMUKillAllHijackedJoesRuleComponent>
{
    [Dependency] private RMCPlanetSystem _rmcPlanet = default!;
    [Dependency] private CMURoundStatisticsSystem _roundStats = default!;

    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUJoeThreatUnitComponent, MobStateChangedEvent>(OnUnitMobStateChanged);
        SubscribeLocalEvent<CMUJoeThreatUnitComponent, ComponentRemove>(OnUnitRemove);
    }

    private void OnUnitMobStateChanged(Entity<CMUJoeThreatUnitComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        var rules = QueryActiveRules();
        while (rules.MoveNext(out _, out _, out var rule, out _))
            rule.NextCheck = TimeSpan.Zero;
    }

    /// <summary>
    /// A cure removes the unit from the total; a deleted or gibbed unit stays counted, as eliminated.
    /// </summary>
    private void OnUnitRemove(Entity<CMUJoeThreatUnitComponent> ent, ref ComponentRemove args)
    {
        var rules = QueryActiveRules();
        while (rules.MoveNext(out _, out _, out var rule, out _))
        {
            rule.HadUnits = true;
            if (TerminatingOrDeleted(ent))
                rule.Units.Add(ent);
            else
                rule.Units.Remove(ent);

            rule.NextCheck = TimeSpan.Zero;
        }
    }

    protected override void ActiveTick(EntityUid uid, CMUKillAllHijackedJoesRuleComponent rule,
        GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, rule, gameRule, frameTime);

        if (GameTicker.RunLevel != GameRunLevel.InRound || Timing.CurTime < rule.NextCheck)
            return;

        // One reconciliation for all deaths/removals since the last tick. Poll for moves and missed events too.
        rule.NextCheck = Timing.CurTime + CheckEvery;
        var units = EntityQueryEnumerator<CMUJoeThreatUnitComponent>();
        while (units.MoveNext(out var unitUid, out _))
            rule.Units.Add(unitUid);

        if (rule.Units.Count > 0)
            rule.HadUnits = true;
        else if (!rule.HadUnits)
            return;

        var eliminated = 0;
        foreach (var unit in rule.Units)
        {
            if (IsEliminated(unit))
                eliminated++;
        }

        if (!ThreatRuleHelper.MeetsRequiredPercent(eliminated, rule.Units.Count, Math.Clamp(rule.Percent, 1, 100)))
            return;

        _roundStats.RecordThreatDefeatedRule("CMUKillAllHijackedJoesRule");
        GameTicker.EndRound(Loc.GetString("cmu-working-joes-colony-wins"));
    }

    /// <summary>
    /// Dead, deleted, or not on the planet (the ship left with it, or it never got off). The planet's underground
    /// and elevated levels count as the planet.
    /// </summary>
    public bool IsEliminated(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return true;

        if (TryComp(uid, out MobStateComponent? mobState) && mobState.CurrentState == MobState.Dead)
            return true;

        var xform = Transform(uid);
        if (_rmcPlanet.IsOnPlanetLevel(xform))
            return false;

        if (xform.GridUid is not { } grid)
            return true;

        // Only the primary grid owns the flight state, even when passengers are on another deck.
        var ship = TryComp(grid, out DropshipDeckComponent? deck) && deck.Ship.IsValid() ? deck.Ship : grid;
        if (TryComp(ship, out CMUThreatShuttleComponent? shipment)
            && shipment.State == CMUThreatShuttleState.Loaded && shipment.LaunchPending)
            return false;

        return !TryComp(ship, out FTLComponent? ftl)
            || ftl.State is not (FTLState.Starting or FTLState.Travelling or FTLState.Arriving)
            || !TryComp(ship, out DropshipComponent? dropship)
            || dropship.Destination is not { } destination
            || HasComp<ThirdPartyDropshipReturnDestinationComponent>(destination)
            || !TryComp(destination, out TransformComponent? landing)
            || !_rmcPlanet.IsOnPlanetLevel(landing);
    }
}

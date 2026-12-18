using Content.Shared.CMU14.Xenomorphs.Pathogen;
using Content.Shared.CMU14.Xenonids;
using Content.Shared._RMC14.CCVar;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Egg;
using Content.Shared._RMC14.Xenonids.Evolution;
using Content.Shared._RMC14.Xenonids.Eye;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.HiveLeader;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared._RMC14.Xenonids.Strain;
using Content.Shared._RMC14.Xenonids.Watch;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._RMC14.Xenonids.Watch;

public sealed partial class XenoWatchSystem
{
    [Dependency] private IConfigurationManager _cmuWatchConfig = default!;
    [Dependency] private DamageableSystem _cmuWatchDamageable = default!;
    [Dependency] private MobThresholdSystem _cmuWatchThreshold = default!;
    [Dependency] private IGameTiming _cmuWatchTiming = default!;

    private readonly Dictionary<(EntityUid Hive, CMUXenoSpecies Species, bool Pathogen), CMUXenoWatchBuiState> _watchRosters = new();
    private TimeSpan _cmuWatchNextUpdate;
    private TimeSpan _cmuWatchUpdateEvery = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// Wires the CMU-owned watch window on top of the inherited watch system. The base system still
    /// sends its simple state; the CMU client ignores that and renders this richer state instead.
    /// </summary>
    private void InitializeCMUWatchWindow()
    {
        Subs.CVar(_cmuWatchConfig, RMCCVars.CMUXenoWatchUpdateEverySeconds, v => _cmuWatchUpdateEvery = TimeSpan.FromSeconds(v), true);

        Subs.BuiEvents<XenoComponent>(XenoWatchUIKey.Key,
            subs =>
            {
                subs.Event<CMUXenoWatchBuiStopMsg>(OnCMUXenoWatchBuiStop);
            });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var time = _cmuWatchTiming.CurTime;
        if (time < _cmuWatchNextUpdate)
            return;

        _cmuWatchNextUpdate = time + _cmuWatchUpdateEvery;

        _watchRosters.Clear();
        var query = EntityQueryEnumerator<XenoComponent, HiveMemberComponent>();
        while (query.MoveNext(out var uid, out var xeno, out _))
        {
            if (!xeno.CMURefresh || !_ui.IsUiOpen(uid, XenoWatchUIKey.Key))
                continue;

            if (BuildCMUWatchState((uid, xeno), reuseRoster: true) is { } state)
                _ui.SetUiState(uid, XenoWatchUIKey.Key, state);
        }

        UpdateCMUWendigoPackWatches();
    }

    /// <summary>
    /// Sends the richer CMU watch state after the base system has opened the window and sent
    /// its simple state. Called from <see cref="OnXenoWatchAction"/>.
    /// </summary>
    private void SendCMUWatchState(Entity<XenoComponent> ent)
    {
        if (BuildCMUWatchState(ent) is { } state)
            _ui.SetUiState(ent.Owner, XenoWatchUIKey.Key, state);
    }

    private void OnCMUXenoWatchBuiStop(Entity<XenoComponent> xeno, ref CMUXenoWatchBuiStopMsg args)
    {
        if (!HasComp<XenoWatchingComponent>(xeno.Owner))
            return;

        if (TryComp(xeno, out ActorComponent? actor))
            Unwatch(xeno.Owner, actor.PlayerSession);
        else if (TryComp(xeno, out QueenEyeComponent? eye) && TryComp(eye.Queen, out ActorComponent? eyeActor))
            Unwatch(xeno.Owner, eyeActor.PlayerSession);
    }

    private CMUXenoWatchBuiState? BuildCMUWatchState(Entity<XenoComponent> ent, bool reuseRoster = false)
    {
        if (_hive.GetHive(ent.Owner) is not { } hive)
            return null;

        var queen = HasComp<XenoAttachedOvipositorComponent>(ent.Owner);
        var canSetLeader = HasComp<HiveLeaderGranterComponent>(ent.Owner);

        var species = GetCMUSpecies(ent.Owner);
        var pathogen = HasComp<CMUPathogenHiveMemberComponent>(ent.Owner);
        var key = (hive.Owner, species, pathogen);
        if (!reuseRoster || !_watchRosters.TryGetValue(key, out var roster))
        {
            roster = BuildRoster(hive, species, pathogen);
            if (reuseRoster)
                _watchRosters[key] = roster;
        }

        var viewer = GetNetEntity(ent.Owner);
        return new CMUXenoWatchBuiState(roster.Xenos.FindAll(row => row.Entity != viewer),
            roster.BurrowedLarva, roster.XenoCount, roster.TierTwoSlots, roster.TierThreeSlots, queen, canSetLeader);
    }

    private CMUXenoWatchBuiState BuildRoster(Entity<HiveComponent> hive, CMUXenoSpecies species, bool pathogen)
    {
        var counted = new List<(EntProtoId Caste, int Tier)>();
        var xenos = new List<CMUXeno>();
        var query = EntityQueryEnumerator<XenoComponent, HiveMemberComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var xeno, out var member, out var metaData))
        {
            if (member.Hive != hive.Owner ||
                _mobState.IsDead(uid) ||
                GetCMUSpecies(uid) != species)
            {
                continue;
            }

            var caste = metaData.EntityPrototype?.ID ?? xeno.Role.Id;

            if (xeno.CountedInSlots)
                counted.Add((caste, xeno.Tier));

            var leader = HasComp<HiveLeaderComponent>(uid);
            var isQueen = HasComp<XenoEvolutionGranterComponent>(uid);
            var isKing = xeno.CMUWatchWindowKing;

            EntProtoId? strainOf = null;
            if (TryComp<XenoStrainComponent>(uid, out var strain))
                strainOf = strain.BaseCaste;

            FixedPoint2 evo = 0;
            if (TryComp<XenoEvolutionComponent>(uid, out var evoComp))
                evo = evoComp.Points;

            var health = FixedPoint2.New(1);
            if (TryComp<DamageableComponent>(uid, out var damageable) &&
                _cmuWatchThreshold.TryGetIncapPercentage(uid, _cmuWatchDamageable.GetTotalDamage((uid, damageable)), out var incap))
            {
                health = 1 - incap.Value;
            }

            xenos.Add(new CMUXeno(
                GetNetEntity(uid),
                Name(uid, metaData),
                metaData.EntityPrototype?.ID,
                health,
                GetCMUPlasmaPercentage(uid),
                evo,
                leader,
                strainOf,
                isQueen,
                isKing));
        }

        // CMU14: the pathogen hive is anchored on its core, not a queen body.
        if (pathogen)
        {
            var structures = EntityQueryEnumerator<XenoStructureMapTrackedComponent, HiveMemberComponent, MetaDataComponent>();
            while (structures.MoveNext(out var uid, out _, out var member, out var metaData))
            {
                if (member.Hive != hive.Owner)
                    continue;

                xenos.Add(new CMUXeno(
                    GetNetEntity(uid),
                    Name(uid, metaData),
                    metaData.EntityPrototype?.ID,
                    1,
                    0,
                    0));
            }
        }

        xenos.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        var total = GetCMUTierTotal(hive, counted.Count);

        return new CMUXenoWatchBuiState(
            xenos,
            hive.Comp.BurrowedLarva,
            counted.Count,
            GetCMUTierSlots(hive, 2, total, counted),
            GetCMUTierSlots(hive, 3, total, counted));
    }

    private CMUXenoSpecies GetCMUSpecies(EntityUid uid)
    {
        return TryComp<CMUXenoSpeciesComponent>(uid, out var species)
            ? species.Species
            : CMUXenoSpecies.Xenomorph;
    }

    private FixedPoint2 GetCMUPlasmaPercentage(EntityUid uid)
    {
        if (!TryComp<XenoPlasmaComponent>(uid, out var plasma) || plasma.MaxPlasma <= 0)
            return FixedPoint2.Zero;

        return (FixedPoint2) plasma.Plasma / plasma.MaxPlasma;
    }

    private static FixedPoint2 GetCMUTierTotal(Entity<HiveComponent> hive, int livingCount)
    {
        // Mirrors the evolution tier check: the larva bank only counts through its slot factor
        // and living xenos add to the denominator.
        double total = 0;
        if (hive.Comp.BurrowedLarvaSlotFactor > 0)
        {
            total = Math.Sqrt(hive.Comp.BurrowedLarva * hive.Comp.BurrowedLarvaSlotFactor);
            total = Math.Min(total, hive.Comp.BurrowedLarva);
        }

        return (FixedPoint2)total + livingCount;
    }

    private FixedPoint2 GetCMUTierSlots(
        Entity<HiveComponent> hive,
        int tier,
        FixedPoint2 total,
        List<(EntProtoId Caste, int Tier)> counted)
    {
        if (!_hive.TryGetTierLimit(new Entity<HiveComponent?>(hive.Owner, hive.Comp), tier, out var limit))
            return FixedPoint2.Zero;

        var free = new Dictionary<EntProtoId, int>(hive.Comp.FreeSlots);
        var existing = 0;
        foreach (var (caste, existingTier) in counted)
        {
            if (existingTier < tier)
                continue;

            if (free.TryGetValue(caste, out var freeCount) && freeCount > 0)
                free[caste] = freeCount - 1;
            else
                existing++;
        }

        var slots = limit * total - existing;
        return slots > 0 ? slots : FixedPoint2.Zero;
    }
}

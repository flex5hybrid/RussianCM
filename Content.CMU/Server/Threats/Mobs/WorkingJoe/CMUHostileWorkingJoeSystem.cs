using Content.Server._RMC14.Humanoid.Markings;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Events;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Humanoid.Markings;
using Content.Shared._RMC14.Input;
using Content.Shared._RMC14.Synth;
using Content.Shared._RMC14.Weapons.Melee;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.Chat;
using Content.Shared.Chat.Prototypes;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.SSDIndicator;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     Awareness, grabs, red eyes and voice for the hostile Working Joe NPC.
///     Wandering, pathing and punches come from its HTN compound (CMUHostileWorkingJoeCompound).
/// </summary>
public sealed partial class CMUHostileWorkingJoeSystem : EntitySystem
{
    /// <summary>Blackboard key the HTN utility operator stores the chosen target under.</summary>
    private const string TargetKey = "Target";

    private const string XenoFaction = "RMCXeno";

    /// <summary>Blackboard key the HTN search branch walks to; see CMUHostileWorkingJoeCompound.</summary>
    public const string SearchKey = "CMUWorkingJoeSearchCoordinates";

    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private RMCIntentsEyeColorSystem _eyes = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private NPCSteeringSystem _steering = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    private readonly HashSet<Entity<MobStateComponent>> _nearby = new();
    private readonly List<EntityUid> _forget = new();

    private EntityQuery<MobStateComponent> _mobQuery;

    public override void Initialize()
    {
        base.Initialize();

        _mobQuery = GetEntityQuery<MobStateComponent>();

        SubscribeLocalEvent<CMUHostileWorkingJoeComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CMUHostileWorkingJoeComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<CMUHostileWorkingJoeComponent, MeleeHitEvent>(OnMeleeHit);
        SubscribeLocalEvent<CMUHostileWorkingJoeComponent, MeleeAttackAttemptEvent>(OnMeleeAttackAttempt);
        SubscribeLocalEvent<CMUHostileWorkingJoeComponent, CMUNpcDoorRefusedEvent>(OnDoorRefused);
        InitializeTools();
    }

    private TimeSpan RandomTime(TimeSpan min, TimeSpan max)
    {
        if (max <= min)
            return min;

        return min + TimeSpan.FromSeconds(_random.NextDouble() * (max - min).TotalSeconds);
    }

    private bool ValidLivingMob(EntityUid uid)
    {
        return !TerminatingOrDeleted(uid) && _mobQuery.HasComp(uid) && _mobState.IsAlive(uid);
    }

    private void OnMapInit(Entity<CMUHostileWorkingJoeComponent> ent, ref MapInitEvent args)
    {
        var now = _timing.CurTime;
        ent.Comp.NextScan = now + ent.Comp.ScanInterval;
        ent.Comp.NextIdle = now + RandomTime(ent.Comp.IdleIntervalMin, ent.Comp.IdleIntervalMax);
        EnsureComp<FactionExceptionComponent>(ent);

        // RMCActiveInputMover strips movers from playerless mobs, which leaves the NPC rooted to its spawn.
        RemComp<RMCActiveInputMoverComponent>(ent);
        EnsureMover(ent);

        // SSD sleep (ic.ssd_sleep_time) knocks out every playerless mob after 10 minutes: the Joe would lie down
        // and never get up again.
        RemCompDeferred<SSDIndicatorComponent>(ent);

        // Hands may not exist yet at map init, so the pickup waits for the first update.
        if (ent.Comp.RareWeapon is { } weapon && _random.Prob(ent.Comp.RareWeaponChance))
            ent.Comp.PendingWeapon = weapon;

        ent.Comp.PendingResetKey = ent.Comp.ResetKey != null && _random.Prob(ent.Comp.ResetKeyChance);
    }

    private void GivePendingWeapon(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        if (ent.Comp.PendingWeapon is not { } weapon)
            return;

        ent.Comp.PendingWeapon = null;
        var item = Spawn(weapon, _transform.GetMapCoordinates(ent));
        if (!_hands.TryPickupAnyHand(ent, item, checkActionBlocker: false, animate: false))
        {
            Log.Warning($"Hostile Working Joe {ToPrettyString(ent)} couldn't hold its {weapon}");
            QueueDel(item);
        }
    }

    /// <summary>
    ///     Routes through and pries doors only while the Joe actually carries a crowbar or similar,
    ///     and not while it is backing off from a door that refused it.
    /// </summary>
    private void UpdateCanPry(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        if (!TryComp(ent, out HTNComponent? htn))
            return;

        var canPry = _timing.CurTime >= ent.Comp.DoorBackoffUntil && _steering.FindPryingTool(ent) != null;
        if (htn.Blackboard.TryGetValue<bool>(NPCBlackboard.NavPry, out var current, EntityManager) && current == canPry)
            return;

        htn.Blackboard.SetValue(NPCBlackboard.NavPry, canPry);
    }

    private void OnDoorRefused(Entity<CMUHostileWorkingJoeComponent> ent, ref CMUNpcDoorRefusedEvent args)
    {
        ent.Comp.DoorBackoffUntil = _timing.CurTime + ent.Comp.DoorBackoff;
        UpdateCanPry(ent);
    }

    private void EnsureMover(EntityUid uid)
    {
        if (!HasComp<ActorComponent>(uid))
            EnsureComp<InputMoverComponent>(uid);
    }

    private void OnDamageChanged(Entity<CMUHostileWorkingJoeComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || !_mobState.IsAlive(ent))
            return;

        var now = _timing.CurTime;

        // Crossing a health step is "injured"; a hit from someone is "attacked". The step wins.
        if (TryCrossInjuredStep(ent))
        {
            if (now >= ent.Comp.NextInjured && TrySayLine(ent, ent.Comp.InjuredLines))
                ent.Comp.NextInjured = now + ent.Comp.InjuredCooldown;

            return;
        }

        if (args.Origin is { } origin && origin != ent.Owner && _mobQuery.HasComp(origin))
        {
            if (IsHuman(origin))
                _faction.AggroEntity(ent.Owner, origin);

            if (now >= ent.Comp.NextAttacked && TrySayLine(ent, ent.Comp.AttackedLines))
                ent.Comp.NextAttacked = now + ent.Comp.AttackedCooldown;

            return;
        }

        if (now >= ent.Comp.NextInjured && TrySayLine(ent, ent.Comp.InjuredLines))
            ent.Comp.NextInjured = now + ent.Comp.InjuredCooldown;
    }

    private void OnMeleeHit(Entity<CMUHostileWorkingJoeComponent> ent, ref MeleeHitEvent args)
    {
        if (!args.IsHit || args.User != ent.Owner || args.HitEntities.Count == 0)
            return;

        EntityUid? victim = null;
        foreach (var hit in args.HitEntities)
        {
            if (hit != ent.Owner && IsHuman(hit) && ValidLivingMob(hit))
            {
                victim = hit;
                break;
            }
        }

        if (victim is not { } target)
            return;

        SetEyesRed(ent, true);

        var now = _timing.CurTime;
        if (now >= ent.Comp.NextAttack && TrySayLine(ent, ent.Comp.AttackLines))
            ent.Comp.NextAttack = now + ent.Comp.AttackCooldown;

        // Already holding them: rarely tighten it into an aggressive grip instead of grabbing again.
        if (TryTightenGrip(ent, target, now))
            return;

        if (now < ent.Comp.NextGrab
            || _pulling.IsPulling(ent)
            || !_random.Prob(ent.Comp.GrabChance))
        {
            return;
        }

        ent.Comp.NextGrab = now + ent.Comp.GrabCooldown;
        if (TryGrab(ent, target))
            ent.Comp.PullStartedAt = now;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUHostileWorkingJoeComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var joe, out var mob))
        {
            GivePendingWeapon((uid, joe));
            GivePendingResetKey((uid, joe));
            UpdateEyes((uid, joe), mob);
            DropDeadBody(uid);

            if (now < joe.NextScan)
                continue;

            joe.NextScan = now + joe.ScanInterval;
            EnsureMover(uid);
            UpdateCanPry((uid, joe));
            if (!_mobState.IsAlive(uid, mob))
                continue;

            Upkeep((uid, joe), now);
            Scan((uid, joe), now);
        }
    }

    private void Scan(Entity<CMUHostileWorkingJoeComponent> ent, TimeSpan now)
    {
        var sawNewHuman = false;
        var sawNewSynth = false;
        var sawXeno = false;
        var sawHuman = false;
        var sawBurning = false;
        EntityUid? closestHuman = null;
        var closestDistance = float.MaxValue;
        var origin = _transform.GetMapCoordinates(ent);

        _nearby.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(ent), ent.Comp.SightRange, _nearby);
        foreach (var other in _nearby)
        {
            if (other.Owner == ent.Owner || !_mobState.IsAlive(other, other.Comp))
                continue;

            if (HasComp<SynthComponent>(other))
            {
                // Other Joes and colony synthetics share corporate factions with the humans; leave them be.
                if (!_faction.IsIgnored(ent.Owner, other))
                    _faction.IgnoreEntity(ent.Owner, other.Owner);

                // Fellow hostile Joes would otherwise register each other all day.
                if (!HasComp<CMUHostileWorkingJoeComponent>(other)
                    && _examine.InRangeUnOccluded(ent, other, ent.Comp.SightRange))
                {
                    sawNewSynth |= !ent.Comp.KnownSynths.ContainsKey(other);
                    ent.Comp.KnownSynths[other] = now;
                }

                continue;
            }

            if (!_examine.InRangeUnOccluded(ent, other, ent.Comp.SightRange))
                continue;

            sawBurning |= HasComp<OnFireComponent>(other);

            if (IsAlien(other))
            {
                sawXeno = true;
                continue;
            }

            if (!IsHuman(other))
                continue;

            sawHuman = true;
            var distance = (_transform.GetMapCoordinates(other).Position - origin.Position).LengthSquared();
            if (distance < closestDistance)
            {
                closestDistance = distance;
                closestHuman = other;
            }

            if (!ent.Comp.KnownHumans.ContainsKey(other))
            {
                sawNewHuman = true;

                // Explicit aggro so every human counts as prey, whatever faction their job gave them.
                _faction.AggroEntity(ent.Owner, other.Owner);
            }

            ent.Comp.KnownHumans[other] = now;
        }

        _forget.Clear();
        foreach (var (human, lastSeen) in ent.Comp.KnownHumans)
        {
            if (TerminatingOrDeleted(human) || now - lastSeen > ent.Comp.ForgetAfter)
                _forget.Add(human);
        }

        foreach (var human in _forget)
            ent.Comp.KnownHumans.Remove(human);

        _forget.Clear();
        foreach (var (synth, lastSeen) in ent.Comp.KnownSynths)
        {
            if (TerminatingOrDeleted(synth) || now - lastSeen > ent.Comp.ForgetAfter)
                _forget.Add(synth);
        }

        foreach (var synth in _forget)
            ent.Comp.KnownSynths.Remove(synth);

        if (closestHuman is { } seen)
        {
            ent.Comp.LastSeenHuman = _transform.GetMoverCoordinates(seen);
            ent.Comp.LastSeenHumanAt = now;
            ClearSearch(ent);
        }
        else if (!sawHuman && TryStartSearch(ent, now))
        {
            return;
        }

        if (sawBurning && now >= ent.Comp.NextFire && TrySayLine(ent, ent.Comp.FireLines))
        {
            ent.Comp.NextFire = now + ent.Comp.FireCooldown;
            return;
        }

        if (sawNewHuman && now >= ent.Comp.NextSpot && TrySayLine(ent, ent.Comp.SpotLines))
        {
            ent.Comp.NextSpot = now + ent.Comp.SpotCooldown;
            return;
        }

        if (sawNewSynth && now >= ent.Comp.NextSynth && TrySayLine(ent, ent.Comp.SynthLines))
        {
            ent.Comp.NextSynth = now + ent.Comp.SynthCooldown;
            return;
        }

        if (sawXeno && now >= ent.Comp.NextXeno && TrySayLine(ent, ent.Comp.XenoLines))
        {
            ent.Comp.NextXeno = now + ent.Comp.XenoCooldown;
            return;
        }

        if (!sawHuman && now >= ent.Comp.NextIdle)
        {
            TrySayLine(ent, ent.Comp.IdleLines);
            ent.Comp.NextIdle = now + RandomTime(ent.Comp.IdleIntervalMin, ent.Comp.IdleIntervalMax);
        }
    }

    /// <summary>
    ///     Adapted from the expedition scavengers' last-known-position search: once every human is out of
    ///     sight, the Joe walks to where it last saw one instead of wandering off.
    /// </summary>
    private bool TryStartSearch(Entity<CMUHostileWorkingJoeComponent> ent, TimeSpan now)
    {
        if (ent.Comp.LastSeenHuman is not { } lastSeen)
            return false;

        ent.Comp.LastSeenHuman = null;
        if (now - ent.Comp.LastSeenHumanAt > ent.Comp.SearchMemory
            || now < ent.Comp.NextSearch
            || !TryComp(ent, out HTNComponent? htn))
        {
            return false;
        }

        ent.Comp.NextSearch = now + ent.Comp.SearchCooldown;
        htn.Blackboard.SetValue(SearchKey, lastSeen);
        TrySayLine(ent, ent.Comp.SearchLines);
        return true;
    }

    private void ClearSearch(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        if (TryComp(ent, out HTNComponent? htn))
            htn.Blackboard.Remove<EntityCoordinates>(SearchKey);
    }

    /// <summary>Red while the HTN has a living human target, back to normal once it loses it.</summary>
    private void UpdateEyes(Entity<CMUHostileWorkingJoeComponent> ent, MobStateComponent mob)
    {
        if (!_mobState.IsAlive(ent, mob))
        {
            // RMCIntentsEyeColorSystem has already set the dead colour.
            ent.Comp.EyesRed = false;
            return;
        }

        var hunting = TryComp(ent, out HTNComponent? htn)
                      && htn.Blackboard.TryGetValue<EntityUid>(TargetKey, out var target, EntityManager)
                      && ValidLivingMob(target)
                      && IsHuman(target);

        SetEyesRed(ent, hunting);
    }

    private void SetEyesRed(Entity<CMUHostileWorkingJoeComponent> ent, bool red)
    {
        if (ent.Comp.EyesRed == red)
            return;

        ent.Comp.EyesRed = red;
        if (red)
        {
            _eyes.SetEyeColor(ent, ent.Comp.HuntingEyeColor);
            return;
        }

        var normal = TryComp(ent, out RMCIntentsEyeColorComponent? intents)
            ? intents.EyeColorHelp
            : Color.FromHex("#00ff00");
        _eyes.SetEyeColor(ent, normal);
    }

    private bool TryCrossInjuredStep(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        if (ent.Comp.InjuredStep >= ent.Comp.InjuredThresholds.Count
            || !_thresholds.TryGetDeadThreshold(ent, out var dead)
            || dead <= 0)
        {
            return false;
        }

        var health = 1f - _damageable.GetTotalDamage(ent.Owner).Float() / dead.Value.Float();
        var crossed = false;
        while (ent.Comp.InjuredStep < ent.Comp.InjuredThresholds.Count
               && health <= ent.Comp.InjuredThresholds[ent.Comp.InjuredStep])
        {
            ent.Comp.InjuredStep++;
            crossed = true;
        }

        return crossed;
    }

    private bool IsAlien(EntityUid uid)
    {
        return HasComp<XenoComponent>(uid) || _faction.IsMember(uid, XenoFaction);
    }

    private bool IsHuman(EntityUid uid)
    {
        return HasComp<HumanoidProfileComponent>(uid)
               && !HasComp<SynthComponent>(uid)
               && !IsAlien(uid);
    }

    /// <summary>
    ///     Speaks a random line from <paramref name="lines"/> and plays its recording,
    ///     the same way the player Working Joe voice menu does.
    /// </summary>
    private bool TrySayLine(Entity<CMUHostileWorkingJoeComponent> ent, List<ProtoId<EmotePrototype>> lines)
    {
        var now = _timing.CurTime;
        if (lines.Count == 0 || now < ent.Comp.NextLine)
            return false;

        var id = _random.Pick(lines);
        if (!_prototype.TryIndex(id, out var emote))
            return false;

        ent.Comp.NextLine = now + ent.Comp.LineSpacing;

        if (emote.ChatMessages.Count > 0)
        {
            _chat.TrySendInGameICMessage(ent.Owner,
                Loc.GetString(_random.Pick(emote.ChatMessages)),
                InGameICChatType.Speak,
                ChatTransmitRange.Normal);
        }

        _audio.PlayPvs(new SoundCollectionSpecifier(WorkingJoeLineSound(id)), ent.Owner);
        return true;
    }

    /// <summary>Recordings for a Working Joe emote line live in a sound collection named after it.</summary>
    public static string WorkingJoeLineSound(ProtoId<EmotePrototype> emote)
    {
        return "AU14" + emote.Id;
    }
}

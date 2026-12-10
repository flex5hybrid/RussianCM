using System.Linq;
using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Server.Radio.EntitySystems;
using Content.Shared._RMC14.Synth;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Chat;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.CMU14.Medical.Medibot;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Containers.ItemSlots;
using Content.Shared._RMC14.Chemistry.Reagent;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using System.Diagnostics.CodeAnalysis;
using Content.Shared.Destructible;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.PDA;
using Content.Shared.Popups;
using Content.Shared.Tools.Systems;
using Content.Shared.Weapons.Melee.Events;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Medical.Medibot;

public sealed partial class CMUMedibotSystem : EntitySystem
{
    private static readonly ProtoId<Content.Shared.Tools.ToolQualityPrototype> Screwing = "Screwing";
    private static readonly ProtoId<Content.Shared.Tools.ToolQualityPrototype> Welding = "Welding";

    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private AppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private RadioSystem _radio = default!;
    [Dependency] private RMCReagentSystem _reagents = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedSolutionContainerSystem _solution = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private Content.Shared.Whitelist.EntityWhitelistSystem _whitelist = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    private readonly HashSet<Entity<HumanoidProfileComponent>> _candidates = new();

    /// <summary>What the bot decided to inject when it started; server only.</summary>
    private readonly Dictionary<EntityUid, string?> _pending = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUMedibotComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CMUMedibotComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CMUMedibotComponent, InteractUsingEvent>(OnInteractUsing, before: new[] { typeof(ItemSlotsSystem) });
        SubscribeLocalEvent<CMUMedibotComponent, CMUMedibotRepairDoAfterEvent>(OnRepair);
        SubscribeLocalEvent<CMUMedibotComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<CMUMedibotComponent, EmpPulseEvent>(OnEmp);
        SubscribeLocalEvent<CMUMedibotComponent, AttackedEvent>(OnAttacked);
        SubscribeLocalEvent<CMUMedibotComponent, DestructionEventArgs>(OnDestruction);

        Subs.BuiEvents<CMUMedibotComponent>(CMUMedibotUiKey.Key, subs =>
        {
            subs.Event<CMUMedibotToggleMessage>(OnToggle);
            subs.Event<CMUMedibotAdjustThresholdMessage>(OnAdjustThreshold);
            subs.Event<CMUMedibotAdjustInjectionMessage>(OnAdjustInjection);
            subs.Event<CMUMedibotEjectMessage>(OnEject);
        });
    }

    private void OnMapInit(Entity<CMUMedibotComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextQuip = _timing.CurTime + ent.Comp.QuipInterval;
        if (TryComp(ent, out ItemSlotsComponent? slots))
            _itemSlots.SetLock((ent.Owner, slots), ent.Comp.BeakerSlot, ent.Comp.Locked);
        UpdateAppearance(ent);
    }

    private void OnShutdown(Entity<CMUMedibotComponent> ent, ref ComponentShutdown args)
    {
        _pending.Remove(ent);
    }

    #region Hands-on

    private void OnInteractUsing(Entity<CMUMedibotComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        var comp = ent.Comp;
        var user = args.User;
        if (HasComp<IdCardComponent>(args.Used) || HasComp<PdaComponent>(args.Used))
        {
            args.Handled = true;
            if (comp.PanelOpen)
            {
                _popup.PopupEntity(Loc.GetString("cmu-medibot-close-panel-first"), ent, user);
                return;
            }

            if (!_access.IsAllowed(user, ent))
            {
                _popup.PopupEntity(Loc.GetString("cmu-medibot-access-denied"), ent, user, PopupType.SmallCaution);
                return;
            }

            SetLocked(ent, !comp.Locked);
            _popup.PopupEntity(Loc.GetString(comp.Locked ? "cmu-medibot-locked" : "cmu-medibot-unlocked"), ent, user);
            return;
        }

        if (_tool.HasQuality(args.Used, Screwing))
        {
            args.Handled = true;
            if (comp.Locked)
            {
                _popup.PopupEntity(Loc.GetString("cmu-medibot-panel-locked"), ent, user);
                return;
            }

            comp.PanelOpen = !comp.PanelOpen;
            Dirty(ent);
            _popup.PopupEntity(Loc.GetString(comp.PanelOpen ? "cmu-medibot-panel-opened" : "cmu-medibot-panel-closed"), ent, user);
            return;
        }

        if (_tool.HasQuality(args.Used, Welding))
        {
            args.Handled = true;
            if (_damageable.GetTotalDamage(ent.Owner) <= 0)
            {
                _popup.PopupEntity(Loc.GetString("cmu-medibot-no-repair-needed", ("bot", ent)), ent, user);
                return;
            }

            if (!comp.PanelOpen)
            {
                _popup.PopupEntity(Loc.GetString("cmu-medibot-repair-panel-closed"), ent, user);
                return;
            }

            _tool.UseTool(args.Used, user, ent, 1f, Welding, new CMUMedibotRepairDoAfterEvent(), fuel: 1f);
            return;
        }

        // CM13: beakers only go in with the controls unlocked; the item slot handles the rest.
        if (comp.Locked && TryComp(ent, out ItemSlotsComponent? itemSlots) && _itemSlots.TryGetSlot((ent.Owner, itemSlots), comp.BeakerSlot, out var slot) && !slot.HasItem && _whitelist.IsWhitelistPassOrNull(slot.Whitelist, args.Used))
        {
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("cmu-medibot-beaker-locked"), ent, user);
        }
    }

    private void OnRepair(Entity<CMUMedibotComponent> ent, ref CMUMedibotRepairDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !ent.Comp.PanelOpen)
            return;

        args.Handled = true;
        _damageable.HealEvenly(ent.Owner, -ent.Comp.RepairAmount, origin: args.User);
        _popup.PopupEntity(Loc.GetString("cmu-medibot-repaired", ("user", args.User), ("bot", ent)), ent);
    }

    private void OnExamined(Entity<CMUMedibotComponent> ent, ref ExaminedEvent args)
    {
        using (args.PushGroup(nameof(CMUMedibotComponent)))
        {
            args.PushMarkup(Loc.GetString(ent.Comp.On ? "cmu-medibot-examine-on" : "cmu-medibot-examine-off"));
            if (ent.Comp.PanelOpen)
                args.PushMarkup(Loc.GetString("cmu-medibot-examine-panel"));

            var damage = _damageable.GetTotalDamage(ent.Owner);
            if (damage > 0)
            {
                var max = ent.Comp.MaxHealth;
                var health = max - damage.Float();
                args.PushMarkup(Loc.GetString(health > max / 3f ? "cmu-medibot-examine-loose" : "cmu-medibot-examine-very-loose", ("bot", ent)));
            }
        }
    }

    private void OnEmp(Entity<CMUMedibotComponent> ent, ref EmpPulseEvent args)
    {
        args.Affected = true;
        args.Disabled = true;
        ent.Comp.Stunned = true;
        ent.Comp.StunnedUntil = _timing.CurTime + (args.Duration > TimeSpan.Zero ? args.Duration : TimeSpan.FromSeconds(30));
        DropPatient(ent, false);
        Dirty(ent);
        UpdateAppearance(ent);
    }

    // CM13: something hitting it makes it scoot a tile away from the attacker.
    private void OnAttacked(Entity<CMUMedibotComponent> ent, ref AttackedEvent args)
    {
        if (args.User == ent.Owner)
            return;

        var xform = Transform(ent);
        if (xform.GridUid is not { } grid || !TryComp(grid, out MapGridComponent? gridComp))
            return;

        var away = _transform.GetWorldPosition(ent) - _transform.GetWorldPosition(args.User);
        if (away.LengthSquared() < 0.01f)
            return;

        var step = MathF.Abs(away.X) >= MathF.Abs(away.Y)
            ? new Vector2(MathF.Sign(away.X), 0)
            : new Vector2(0, MathF.Sign(away.Y));
        var target = _transform.GetWorldPosition(ent) + step;
        var tile = _map.TileIndicesFor(grid, gridComp, new MapCoordinates(target, xform.MapID));
        if (_turf.IsTileBlocked(grid, tile, CollisionGroup.Impassable | CollisionGroup.MidImpassable))
            return;

        _transform.SetWorldPosition(ent, target);
    }

    private void OnDestruction(Entity<CMUMedibotComponent> ent, ref DestructionEventArgs args)
    {
        _popup.PopupCoordinates(Loc.GetString("cmu-medibot-blows-apart", ("bot", ent)), Transform(ent).Coordinates, PopupType.MediumCaution);
    }

    #endregion

    #region Controls

    private bool CanAdjust(Entity<CMUMedibotComponent> ent, EntityUid actor)
    {
        if (!ent.Comp.Locked)
            return true;

        _popup.PopupEntity(Loc.GetString("cmu-medibot-controls-locked"), ent, actor);
        return false;
    }

    private void OnToggle(Entity<CMUMedibotComponent> ent, ref CMUMedibotToggleMessage args)
    {
        var comp = ent.Comp;
        if (args.Setting == CMUMedibotSetting.Power)
        {
            if (!_access.IsAllowed(args.Actor, ent))
            {
                _popup.PopupEntity(Loc.GetString("cmu-medibot-access-denied"), ent, args.Actor, PopupType.SmallCaution);
                return;
            }

            SetOn(ent, !comp.On);
            return;
        }

        if (!CanAdjust(ent, args.Actor))
            return;

        switch (args.Setting)
        {
            case CMUMedibotSetting.Safety:
                comp.SafetyChecks = !comp.SafetyChecks;
                break;
            case CMUMedibotSetting.UseBeaker:
                comp.UseBeaker = !comp.UseBeaker;
                break;
            case CMUMedibotSetting.DeclareTreatment:
                comp.DeclareTreatment = !comp.DeclareTreatment;
                break;
            case CMUMedibotSetting.Voice:
                comp.ShutUp = !comp.ShutUp;
                break;
        }

        Dirty(ent);
    }

    private void OnAdjustThreshold(Entity<CMUMedibotComponent> ent, ref CMUMedibotAdjustThresholdMessage args)
    {
        if (!CanAdjust(ent, args.Actor) || Math.Abs(args.Amount) > 10)
            return;

        ent.Comp.HealThreshold = Math.Clamp(ent.Comp.HealThreshold + args.Amount, ent.Comp.MinHealThreshold, ent.Comp.MaxHealThreshold);
        Dirty(ent);
    }

    private void OnAdjustInjection(Entity<CMUMedibotComponent> ent, ref CMUMedibotAdjustInjectionMessage args)
    {
        if (!CanAdjust(ent, args.Actor) || Math.Abs(args.Amount) > 5)
            return;

        ent.Comp.InjectionAmount = Math.Clamp(ent.Comp.InjectionAmount + args.Amount, ent.Comp.MinInjectionAmount, ent.Comp.MaxInjectionAmount);
        Dirty(ent);
    }

    private void OnEject(Entity<CMUMedibotComponent> ent, ref CMUMedibotEjectMessage args)
    {
        if (ent.Comp.Locked)
        {
            _popup.PopupEntity(Loc.GetString("cmu-medibot-eject-locked"), ent, args.Actor);
            return;
        }

        if (TryComp(ent, out ItemSlotsComponent? itemSlots) && _itemSlots.TryGetSlot((ent.Owner, itemSlots), ent.Comp.BeakerSlot, out var slot))
            _itemSlots.TryEjectToHands(ent, slot, args.Actor);
    }

    private void SetLocked(Entity<CMUMedibotComponent> ent, bool locked)
    {
        ent.Comp.Locked = locked;
        if (TryComp(ent, out ItemSlotsComponent? slots))
            _itemSlots.SetLock((ent.Owner, slots), ent.Comp.BeakerSlot, locked);
        Dirty(ent);
    }

    public void SetOn(Entity<CMUMedibotComponent> ent, bool on)
    {
        if (ent.Comp.On == on)
            return;

        ent.Comp.On = on;
        if (!on)
        {
            DropPatient(ent, false);
            ent.Comp.LastFound = _timing.CurTime;
        }

        Dirty(ent);
        UpdateAppearance(ent);
    }

    private void UpdateAppearance(Entity<CMUMedibotComponent> ent)
    {
        var state = ent.Comp.Stunned ? CMUMedibotState.Stunned
            : !ent.Comp.On ? CMUMedibotState.Off
            : ent.Comp.Injecting ? CMUMedibotState.Injecting
            : CMUMedibotState.On;
        _appearance.SetData(ent, CMUMedibotVisuals.State, state);
    }

    #endregion

    #region Behaviour

    public bool IsActive(Entity<CMUMedibotComponent> ent)
    {
        return ent.Comp.On && !ent.Comp.Stunned;
    }

    /// <summary>
    /// Hurt humans it can see, best first: the patient it's already on, then nearest. Skips the one it just gave up
    /// on for a while, like CM13.
    /// </summary>
    public List<EntityUid> FindPatients(Entity<CMUMedibotComponent> ent)
    {
        var result = new List<EntityUid>();
        var comp = ent.Comp;
        if (!IsActive(ent))
            return result;

        if (comp.Patient is { } current && IsValidPatient(current) && Assess(ent, current) &&
            _examine.InRangeUnOccluded(ent, current, comp.SearchRange))
        {
            result.Add(current);
        }

        _candidates.Clear();
        _lookup.GetEntitiesInRange(Transform(ent).Coordinates, comp.SearchRange, _candidates, LookupFlags.Uncontained);
        var origin = _transform.GetWorldPosition(ent);
        foreach (var candidate in _candidates.OrderBy(c => (_transform.GetWorldPosition(c) - origin).LengthSquared()))
        {
            var uid = candidate.Owner;
            if (uid == comp.Patient || !IsValidPatient(uid))
                continue;

            if (uid == comp.OldPatient && _timing.CurTime < comp.LastFound + comp.PatientCooldown)
                continue;

            if (!_examine.InRangeUnOccluded(ent, uid, comp.SearchRange) || !Assess(ent, uid))
                continue;

            result.Add(uid);
        }

        return result;
    }

    private bool IsValidPatient(EntityUid uid)
    {
        return !TerminatingOrDeleted(uid) &&
               HasComp<HumanoidProfileComponent>(uid) &&
               !HasComp<SynthComponent>(uid) &&
               !HasComp<YautjaComponent>(uid) &&
               HasComp<MobStateComponent>(uid) &&
               !_mobState.IsDead(uid);
    }

    private bool TryGetBloodstream(EntityUid patient, [NotNullWhen(true)] out Entity<SolutionComponent>? soln, [NotNullWhen(true)] out Solution? solution)
    {
        return _solution.TryGetInjectableSolution(patient, out soln, out solution);
    }

    private bool TryGetBeaker(Entity<CMUMedibotComponent> ent, [NotNullWhen(true)] out Entity<SolutionComponent>? soln, [NotNullWhen(true)] out Solution? solution)
    {
        soln = null;
        solution = null;
        return _itemSlots.GetItemOrNull(ent.Owner, ent.Comp.BeakerSlot) is { } beaker &&
               _solution.TryGetFitsInDispenser(beaker, out soln, out solution);
    }

    private FixedPoint2 GroupDamage(EntityUid patient, string group)
    {
        if (!_damageable.GetDamagePerGroup(patient).TryGetValue(group, out var amount))
        {
            return FixedPoint2.Zero;
        }

        return amount;
    }

    private bool Hurt(Entity<CMUMedibotComponent> ent, EntityUid patient, CMUMedibotTreatment treatment)
    {
        return GroupDamage(patient, treatment.Group) >= ent.Comp.HealThreshold + treatment.ExtraThreshold;
    }

    /// <summary>CM13's assess_patient: does this person need (and can they safely take) a dose?</summary>
    public bool Assess(Entity<CMUMedibotComponent> ent, EntityUid patient)
    {
        var comp = ent.Comp;
        if (!IsValidPatient(patient) || !TryGetBloodstream(patient, out _, out var blood))
            return false;

        if (comp.SafetyChecks)
        {
            foreach (var reagent in blood.Contents)
            {
                if (!_reagents.TryIndex(reagent.Reagent.Prototype, out var proto) || proto.Overdose is not { } overdose)
                    continue;

                if (reagent.Quantity + comp.InjectionAmount >= overdose)
                    return false;
            }
        }

        if (comp.UseBeaker && TryGetBeaker(ent, out _, out var beaker) && beaker.Volume > 0 &&
            comp.Treatments.Any(t => Hurt(ent, patient, t)))
        {
            foreach (var reagent in beaker.Contents)
            {
                if (blood.GetTotalPrototypeQuantity(reagent.Reagent.Prototype) <= 0)
                    return true;
            }
        }

        foreach (var treatment in comp.Treatments)
        {
            if (Hurt(ent, patient, treatment) && blood.GetTotalPrototypeQuantity(treatment.Reagent) <= 0)
                return true;
        }

        return false;
    }

    /// <summary>CM13's medicate_patient choice: the beaker if it helps, else the first treatment that's needed.</summary>
    private bool TryChooseTreatment(Entity<CMUMedibotComponent> ent, EntityUid patient, out string? reagent)
    {
        reagent = null;
        var comp = ent.Comp;
        if (!TryGetBloodstream(patient, out _, out var blood))
            return false;

        if (comp.UseBeaker && TryGetBeaker(ent, out _, out var beaker) && beaker.Volume > 0)
        {
            foreach (var inBeaker in beaker.Contents)
            {
                if (blood.GetTotalPrototypeQuantity(inBeaker.Reagent.Prototype) > 0)
                    continue;

                return true; // null reagent = from the beaker
            }
        }

        foreach (var treatment in comp.Treatments)
        {
            if (!Hurt(ent, patient, treatment) || blood.GetTotalPrototypeQuantity(treatment.Reagent) > 0)
                continue;

            reagent = treatment.Reagent;
            return true;
        }

        return false;
    }

    /// <summary>The bot has locked onto someone: call out to them (not too often) and point.</summary>
    public void SetPatient(Entity<CMUMedibotComponent> ent, EntityUid patient)
    {
        var comp = ent.Comp;
        if (comp.Patient == patient)
            return;

        comp.Patient = patient;
        comp.OldPatient = patient;
        comp.LastFound = _timing.CurTime;
        Dirty(ent);

        if (_timing.CurTime < comp.LastAnnounce + comp.AnnounceCooldown)
            return;

        comp.LastAnnounce = _timing.CurTime;
        Speak(ent, Loc.GetString(_random.Pick(comp.FoundLines), ("name", Name(patient))));
        _popup.PopupEntity(Loc.GetString("cmu-medibot-points", ("bot", ent), ("target", patient)), ent);
    }

    /// <summary>Stop treating the current patient and leave them alone for a bit.</summary>
    public void DropPatient(Entity<CMUMedibotComponent> ent, bool keepCooldown = true)
    {
        var comp = ent.Comp;
        if (comp.Patient != null)
            comp.OldPatient = comp.Patient;

        comp.Patient = null;
        comp.Injecting = false;
        if (keepCooldown)
            comp.LastFound = _timing.CurTime;

        _pending.Remove(ent);
        Dirty(ent);
        UpdateAppearance(ent);
    }

    public enum TreatResult : byte
    {
        Running,
        Finished,
        Failed,
    }

    /// <summary>Begins the three-second injection, or ends the visit if there's nothing left to treat.</summary>
    public TreatResult BeginTreatment(Entity<CMUMedibotComponent> ent, EntityUid patient)
    {
        var comp = ent.Comp;
        if (!IsActive(ent) || TerminatingOrDeleted(patient))
            return TreatResult.Failed;

        if (_mobState.IsDead(patient))
        {
            Speak(ent, Loc.GetString(_random.Pick(comp.DeathLines)));
            DropPatient(ent);
            return TreatResult.Failed;
        }

        if (!TryChooseTreatment(ent, patient, out var reagent))
        {
            Speak(ent, Loc.GetString(_random.Pick(comp.DoneLines)));
            DropPatient(ent);
            return TreatResult.Finished;
        }

        comp.Patient = patient;
        comp.Injecting = true;
        comp.InjectEnd = _timing.CurTime + comp.InjectDelay;
        _pending[ent] = reagent;
        Dirty(ent);
        UpdateAppearance(ent);
        _popup.PopupEntity(Loc.GetString("cmu-medibot-trying-inject", ("bot", ent), ("target", patient)), ent, PopupType.MediumCaution);
        return TreatResult.Running;
    }

    public TreatResult UpdateTreatment(Entity<CMUMedibotComponent> ent, EntityUid patient)
    {
        var comp = ent.Comp;
        if (!comp.Injecting)
            return TreatResult.Finished;

        if (!IsActive(ent) || TerminatingOrDeleted(patient) ||
            !_transform.InRange(Transform(ent).Coordinates, Transform(patient).Coordinates, comp.InjectRange + 0.5f))
        {
            comp.Injecting = false;
            _pending.Remove(ent);
            Dirty(ent);
            UpdateAppearance(ent);
            return TreatResult.Failed;
        }

        if (_timing.CurTime < comp.InjectEnd)
            return TreatResult.Running;

        comp.Injecting = false;
        _pending.Remove(ent, out var reagent);
        if (!Assess(ent, patient))
        {
            _popup.PopupEntity(Loc.GetString("cmu-medibot-safety", ("bot", ent)), ent, PopupType.MediumCaution);
        }
        else if (Inject(ent, patient, reagent))
        {
            _audio.PlayPvs(comp.InjectSound, ent);
            _popup.PopupEntity(Loc.GetString("cmu-medibot-injects", ("bot", ent), ("target", patient)), ent, PopupType.MediumCaution);
            if (comp.DeclareTreatment)
                DeclareTreatment(ent, patient, reagent);
        }

        Dirty(ent);
        UpdateAppearance(ent);
        return TreatResult.Finished;
    }

    private bool Inject(Entity<CMUMedibotComponent> ent, EntityUid patient, string? reagent)
    {
        if (!TryGetBloodstream(patient, out var blood, out _))
            return false;

        var amount = (FixedPoint2) ent.Comp.InjectionAmount;
        if (reagent == null)
        {
            if (!TryGetBeaker(ent, out var beaker, out _))
                return false;

            var split = _solution.SplitSolution(beaker.Value, amount);
            return _solution.TryAddSolution(blood.Value, split);
        }

        return _solution.TryAddReagent(blood.Value, reagent, amount, out _);
    }

    private void DeclareTreatment(Entity<CMUMedibotComponent> ent, EntityUid patient, string? reagent)
    {
        var what = reagent != null && _reagents.TryIndex(reagent, out var proto)
            ? proto.LocalizedName
            : Loc.GetString("cmu-medibot-beaker-contents");
        var message = Loc.GetString("cmu-medibot-declare", ("bot", Name(ent)), ("target", Name(patient)), ("reagent", what));
        _radio.SendRadioMessage(ent, message, ent.Comp.RadioChannel, ent);
    }

    public void EndTreatment(Entity<CMUMedibotComponent> ent)
    {
        if (!ent.Comp.Injecting)
            return;

        ent.Comp.Injecting = false;
        _pending.Remove(ent);
        Dirty(ent);
        UpdateAppearance(ent);
    }

    private void Speak(Entity<CMUMedibotComponent> ent, string message)
    {
        if (!ent.Comp.On || ent.Comp.ShutUp)
            return;

        _chat.TrySendInGameICMessage(ent, message, InGameICChatType.Speak, false, ignoreActionBlocker: true);
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUMedibotComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            var ent = (uid, comp);
            if (comp.Stunned && now >= comp.StunnedUntil)
            {
                comp.Stunned = false;
                Dirty(uid, comp);
                UpdateAppearance(ent);
            }

            if (now < comp.NextQuip)
                continue;

            comp.NextQuip = now + comp.QuipInterval;
            if (IsActive(ent) && comp.Patient == null && _random.Prob(comp.QuipChance))
                Speak(ent, Loc.GetString(_random.Pick(comp.IdleLines)));
        }
    }
}

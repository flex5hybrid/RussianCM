using Content.Shared._RMC14.Doors;
using Content.Shared._RMC14.Explosion;
using Content.Shared._RMC14.Repairable;
using Content.Shared.CMU14.Insurgency;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Examine;
using Content.Shared.GameTicking.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Shared.Map.Components;
using Robust.Shared.Serialization.Manager;

namespace Content.Server.CMU14.Insurgency;

public sealed partial class CMUInsurgencyDoorRepairSystem : EntitySystem
{
    [Dependency] private IComponentFactory _components = default!;
    [Dependency] private SharedStackSystem _stacks = default!;
    [Dependency] private RMCRepairableSystem _repair = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private SharedDoorSystem _doors = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DamageableSystem _damage = default!;

    // Map instances can customize button links, access, alert locks and presentation independently
    // of the prototype. Restore these before MapInit so initialization observes the original settings.
    private static readonly string[] DoorSettings =
        ["RMCPodDoor", "AccessReader", "RMCOpenOnAlertLevel", "CMUAdjutantLockDoor", "Corrodible", "SpriteSetRenderOrder"];

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUInsurgencyDoorRepairRuleComponent, GameRuleStartedEvent>(OnRuleStarted);
        SubscribeLocalEvent<CMUInsurgencyDoorRepairRuleComponent, GameRuleEndedEvent>(OnRuleEnded);
        SubscribeLocalEvent<RMCPodDoorComponent, MapInitEvent>(OnDoorMapInit);
        SubscribeLocalEvent<CMUInsurgencyDoorComponent, EntityTerminatingEvent>(OnDoorTerminating);
        SubscribeLocalEvent<CMUInsurgencyDoorComponent, ExaminedEvent>(OnDoorExamined);
        SubscribeLocalEvent<CMUInsurgencyDoorComponent, InteractUsingEvent>(OnDoorInteract);
        SubscribeLocalEvent<CMUInsurgencyDoorComponent, CMURebuildDoorDoAfterEvent>(OnRepair);
        SubscribeLocalEvent<CMUInsurgencyDoorFrameComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<CMUInsurgencyDoorFrameComponent, InteractUsingEvent>(OnInteract);
        SubscribeLocalEvent<CMUInsurgencyDoorFrameComponent, CMURebuildDoorDoAfterEvent>(OnRebuild);
    }

    private CMUInsurgencyDoorRepairRuleComponent? ActiveRule()
    {
        var rules = EntityQueryEnumerator<CMUInsurgencyDoorRepairRuleComponent, ActiveGameRuleComponent>();
        return rules.MoveNext(out _, out var rule, out _) ? rule : null;
    }

    private void OnRuleStarted(Entity<CMUInsurgencyDoorRepairRuleComponent> ent, ref GameRuleStartedEvent args)
    {
        var doors = AllEntityQuery<RMCPodDoorComponent>();
        while (doors.MoveNext(out var uid, out _))
            EnableDoor(uid, ent.Comp);
    }

    private void OnDoorMapInit(Entity<RMCPodDoorComponent> ent, ref MapInitEvent args)
    {
        if (ActiveRule() is { } rule)
            EnableDoor(ent, rule);
    }

    private void EnableDoor(EntityUid door, CMUInsurgencyDoorRepairRuleComponent rule)
    {
        // Both destructible shutter families inherit this marker. Indestructible variants do not.
        if (!HasComp<RMCWallExplosionDeletableComponent>(door) || HasComp<CMUInsurgencyDoorComponent>(door))
            return;

        var marker = EnsureComp<CMUInsurgencyDoorComponent>(door);
        marker.Site = Transform(door).Coordinates;
        marker.Rotation = Transform(door).LocalRotation;
        foreach (var name in rule.DoorRepairComponents.Keys)
        {
            if (!HasComp(door, _components.GetRegistration(name).Type))
                marker.Granted.Add(name);
        }
        EntityManager.AddComponents(door, rule.DoorRepairComponents, removeExisting: false);
    }

    private void OnRuleEnded(Entity<CMUInsurgencyDoorRepairRuleComponent> ent, ref GameRuleEndedEvent args)
    {
        if (ActiveRule() != null)
            return;

        var doors = AllEntityQuery<CMUInsurgencyDoorComponent>();
        while (doors.MoveNext(out var uid, out var marker))
        {
            foreach (var name in marker.Granted)
                RemComp(uid, _components.GetRegistration(name).Type);
            RemCompDeferred<CMUInsurgencyDoorComponent>(uid);
        }

        var frames = AllEntityQuery<CMUInsurgencyDoorFrameComponent>();
        while (frames.MoveNext(out var uid, out _))
            QueueDel(uid);
    }

    private void OnDoorTerminating(Entity<CMUInsurgencyDoorComponent> ent, ref EntityTerminatingEvent args)
    {
        // Vehicle destruction and direct explosion deletion both pass here before the transform detaches.
        var xform = Transform(ent);
        // A blast may have removed the floor (and unanchored the door) in this same tick.
        var site = xform.Anchored ? xform.Coordinates : ent.Comp.Site;
        var rotation = xform.Anchored ? xform.LocalRotation : ent.Comp.Rotation;
        var grid = site.EntityId;
        if (!HasComp<MapGridComponent>(grid) || Transform(grid).MapUid is not { } map ||
            TerminatingOrDeleted(grid) || TerminatingOrDeleted(map) ||
            EntityManager.IsQueuedForDeletion(grid) || EntityManager.IsQueuedForDeletion(map) ||
            ActiveRule() == null || args.Entity.Comp.EntityPrototype is not { } prototype)
            return;

        var frame = SpawnAttachedTo("CMUInsurgencyDoorFrame", site, rotation: rotation);
        var data = Comp<CMUInsurgencyDoorFrameComponent>(frame);
        data.Site = site;
        data.DoorPrototype = prototype.ID;
        data.DoorName = Name(ent);
        data.DoorDescription = args.Entity.Comp.EntityDescription;
        data.WasOpen = Comp<DoorComponent>(ent).State is DoorState.Open or DoorState.Opening;
        foreach (var name in DoorSettings)
        {
            if (EntityManager.TryGetComponent(ent, _components.GetRegistration(name).Type, out var setting))
                data.DoorSettings[name] = new(_serialization.CreateCopy(setting, notNullableOverride: true));
        }
    }

    private string Instructions(CMUInsurgencyDoorFrameComponent frame) =>
        frame.Plated ? Loc.GetString("cmu-door-frame-plated", ("seconds", frame.RebuildTime.TotalSeconds))
            : Loc.GetString("cmu-door-frame-needs-sheets", ("count", frame.SheetsRequired));

    private void OnDoorExamined(Entity<CMUInsurgencyDoorComponent> door, ref ExaminedEvent args)
    {
        if (_damage.GetTotalDamage(door.Owner) > 0)
            args.PushMarkup(Loc.GetString("cmu-insurgency-door-damaged"));
    }

    private void OnExamined(Entity<CMUInsurgencyDoorFrameComponent> frame, ref ExaminedEvent args)
    {
        args.PushMarkup(Instructions(frame.Comp));
    }

    private void OnDoorInteract(Entity<CMUInsurgencyDoorComponent> door, ref InteractUsingEvent args)
    {
        if (args.Handled || !HasComp<BlowtorchComponent>(args.Used) || ActiveRule() == null ||
            _damage.GetTotalDamage(door.Owner) <= 0)
            return;

        args.Handled = true;
        StartWeld(door, args.User, args.Used, TimeSpan.FromSeconds(4));
    }

    private void OnRepair(Entity<CMUInsurgencyDoorComponent> door, ref CMURebuildDoorDoAfterEvent args)
    {
        if (_damage.GetTotalDamage(door.Owner) <= 0 || !FinishWeld(door, args))
            return;

        _damage.HealEvenly(door.Owner, -150, origin: args.User);
        args.Repeat = _damage.GetTotalDamage(door.Owner) > 0;
        if (!args.Repeat)
            _popup.PopupEntity(Loc.GetString("rmc-repairable-finish-self", ("target", door.Owner)), door, args.User);
    }

    private void OnInteract(Entity<CMUInsurgencyDoorFrameComponent> frame, ref InteractUsingEvent args)
    {
        if (args.Handled || frame.Comp.DoorPrototype == null || ActiveRule() == null)
            return;

        var xform = Transform(frame);
        if (xform.Coordinates != frame.Comp.Site ||
            !xform.Anchored && !_transform.AnchorEntity((frame.Owner, xform, MetaData(frame)), frame.Comp.Site))
            return;

        if (TryComp<StackComponent>(args.Used, out var stack) && stack.StackTypeId == "CMPlasteel")
        {
            args.Handled = true;
            if (!frame.Comp.Plated && _stacks.TryUse((args.Used, stack), frame.Comp.SheetsRequired))
                frame.Comp.Plated = true;
            _popup.PopupEntity(Instructions(frame.Comp), frame, args.User);
            return;
        }

        if (!HasComp<BlowtorchComponent>(args.Used))
            return;

        args.Handled = true;
        if (!frame.Comp.Plated)
        {
            _popup.PopupEntity(Instructions(frame.Comp), frame, args.User);
            return;
        }

        StartWeld(frame, args.User, args.Used, frame.Comp.RebuildTime);
    }

    private void StartWeld(EntityUid target, EntityUid user, EntityUid tool, TimeSpan duration)
    {
        if (!_repair.UseFuel(tool, user, 1, attempt: true))
            return;

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, duration,
            new CMURebuildDoorDoAfterEvent(), target, target, tool)
        {
            NeedHand = true,
            BreakOnHandChange = true,
            BreakOnMove = true,
        });
    }

    private bool FinishWeld(EntityUid target, CMURebuildDoorDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || EntityManager.IsQueuedForDeletion(target) || ActiveRule() == null ||
            args.Used is not { } tool || !_hands.TryGetActiveItem(args.User, out var held) ||
            tool != held || !_repair.UseFuel(tool, args.User, 1))
            return false;

        args.Handled = true;
        return true;
    }

    private void OnRebuild(Entity<CMUInsurgencyDoorFrameComponent> frame, ref CMURebuildDoorDoAfterEvent args)
    {
        if (!frame.Comp.Plated || frame.Comp.DoorPrototype is not { } prototype || !Transform(frame).Anchored ||
            Transform(frame).Coordinates != frame.Comp.Site || !FinishWeld(frame, args))
            return;

        var xform = Transform(frame);
        var door = SpawnAttachedTo(prototype, xform.Coordinates, frame.Comp.DoorSettings, xform.LocalRotation);
        _metadata.SetEntityName(door, frame.Comp.DoorName);
        _metadata.SetEntityDescription(door, frame.Comp.DoorDescription);
        var state = Comp<DoorComponent>(door).State;
        if (frame.Comp.WasOpen && state == DoorState.Closed)
            _doors.StartOpening(door);
        else if (!frame.Comp.WasOpen && state == DoorState.Open)
            _doors.TryClose(door);
        QueueDel(frame);
        _popup.PopupEntity(Loc.GetString("cmu-door-frame-restored", ("door", door)), door);
    }
}

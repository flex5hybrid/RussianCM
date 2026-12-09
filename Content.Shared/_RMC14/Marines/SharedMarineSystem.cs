using Content.Shared.CMU14.Radio; // CMU14: issued portable radios can be clipped.
using Content.Shared._RMC14.IdentityManagement;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.NPC.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Shared._RMC14.Marines;

public abstract partial class SharedMarineSystem : EntitySystem
{
    [Dependency] private CMUVoiceRadioSystem _portableRadio = default!; // CMU14
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GrantMarineIconsComponent, GotEquippedEvent>(OnGotEquipped);
        SubscribeLocalEvent<GrantMarineIconsComponent, GotUnequippedEvent>(OnGotUnequipped);
        SubscribeLocalEvent<GrantMarineIconsComponent, CMUVoiceRadioMountEvent>(OnPortableRadioMount); // CMU14
        SubscribeLocalEvent<MarineComponent, RMCGetFixedIdentityEvent>(OnIdentificationAttempt);
        SubscribeLocalEvent<MarineComponent, GetMarineIconEvent>(OnMarineGetIcon);
    }

    private void OnIdentificationAttempt(Entity<MarineComponent> ent, ref RMCGetFixedIdentityEvent args)
    {
        var hive = _hive.GetHive(args.Identified);
        if (hive is null)
            return;
        if (hive.Value.Comp.Corrupted || _hive.IsAllyOfHive(ent, hive))
        {
            args.Cancelled = true;
        }
    }

    private void OnGotEquipped(Entity<GrantMarineIconsComponent> ent, ref GotEquippedEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if ((ent.Comp.Slots & args.SlotFlags) == 0)
            return;

        GiveMarineHud(args.EquipTarget, ent.Comp.Factions, ent.Comp.BypassFactionIcons);
    }

    // CMU14: preserve the issued equipment feature when the radio is moved to armor.
    private void OnPortableRadioMount(Entity<GrantMarineIconsComponent> ent, ref CMUVoiceRadioMountEvent change)
    {
        if (change.Mounted)
            GiveMarineHud(change.Wearer, ent.Comp.Factions, ent.Comp.BypassFactionIcons);
        else if (!_inventory.TryGetInventoryEntity<GrantMarineIconsComponent>(change.Wearer, out _)
            && !_portableRadio.HasMountedFeature<GrantMarineIconsComponent>(change.Wearer))
            RemCompDeferred<ShowMarineIconsComponent>(change.Wearer);
    }

    private void OnGotUnequipped(Entity<GrantMarineIconsComponent> ent, ref GotUnequippedEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if ((ent.Comp.Slots & args.SlotFlags) == 0)
            return;

        if (!_inventory.TryGetInventoryEntity<GrantMarineIconsComponent>(args.EquipTarget, out _)
            && !_portableRadio.HasMountedFeature<GrantMarineIconsComponent>(args.EquipTarget)) // CMU14
            RemCompDeferred<ShowMarineIconsComponent>(args.EquipTarget);
    }

    private void OnMarineGetIcon(Entity<MarineComponent> marine, ref GetMarineIconEvent args)
    {
        if (marine.Comp.Icon is { } icon)
            args.Icon = icon;
    }

    public GetMarineIconEvent GetMarineIcon(EntityUid uid)
    {
        var ev = new GetMarineIconEvent();
        RaiseLocalEvent(uid, ref ev);
        return ev;
    }

    public void SetMarineIcon(EntityUid marine, SpriteSpecifier specifier)
    {
        if (!TryComp<MarineComponent>(marine, out var comp))
            return;

        comp.Icon = _serialization.CreateCopy(specifier, notNullableOverride: true);
        Dirty(marine, comp);
    }

    public void ClearMarineIcon(EntityUid marine)
    {
        if (TryComp<MarineComponent>(marine, out var comp))
        {
            comp.Icon = null;
            Dirty(marine, comp);
        }
    }

    public void MakeMarine(EntityUid uid, SpriteSpecifier? icon, bool hideIcon = false)
    {
        var marine = EnsureComp<MarineComponent>(uid);
        marine.Icon = hideIcon ? null : _serialization.CreateCopy(icon);
        Dirty(uid, marine);
    }

    public void ClearIcon(Entity<MarineComponent> marine)
    {
        marine.Comp.Icon = null;
        Dirty(marine);
    }

    public Dictionary<ProtoId<NpcFactionPrototype>, SpriteSpecifier>? GetFactionIcons(EntityUid uid)
    {
        if (TryComp<MarineComponent>(uid, out var marine))
            return marine.GenericFactionIcons;

        return null;
    }

    public void GiveMarineHud(EntityUid uid, List<ProtoId<NpcFactionPrototype>>? faction, bool bypassIcons)
    {
        var icons = EnsureComp<ShowMarineIconsComponent>(uid);
        icons.Factions = faction;
        icons.BypassFactionIcons = bypassIcons;
        Dirty(uid, icons);
    }
}

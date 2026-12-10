using Content.Shared.CMU14.StabFragile;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio.Systems;

namespace Content.Server.CMU14.StabFragile;

public sealed partial class CMUStabFragileSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUStabFragileComponent, InteractUsingEvent>(OnInteractUsing);
    }

    private void OnInteractUsing(Entity<CMUStabFragileComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !IsBlade(args.Used))
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString(ent.Comp.Popup, ("target", ent.Owner), ("used", args.Used)), ent, args.User, PopupType.SmallCaution);
        _audio.PlayPvs(ent.Comp.Sound, Transform(ent).Coordinates);
        QueueDel(ent);
    }

    // CM13 checks sharp >= IS_SHARP_ITEM_SIMPLE; here, anything that cuts or stabs counts.
    private bool IsBlade(EntityUid used)
    {
        if (!TryComp(used, out MeleeWeaponComponent? melee))
            return false;

        return melee.Damage.DamageDict.TryGetValue("Slash", out var slash) && slash > 0 ||
               melee.Damage.DamageDict.TryGetValue("Piercing", out var pierce) && pierce > 0;
    }
}

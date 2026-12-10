using Content.Shared.CMU14.CharonsCrucible;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tag;
using Content.Shared.Tools.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.CharonsCrucible;

/// <summary>
/// Any blade tears a <see cref="CMURippableComponent"/> down at once (CM13 /obj/structure/sign/flag/simple).
/// </summary>
public sealed partial class CMURippableSystem : EntitySystem
{
    private static readonly ProtoId<TagPrototype> KnifeTag = "Knife";
    private static readonly string SlicingQuality = "Slicing";
    private static readonly string SlashDamage = "Slash";

    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private SharedToolSystem _tool = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMURippableComponent, InteractUsingEvent>(OnInteractUsing);
    }

    private void OnInteractUsing(Entity<CMURippableComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !IsBlade(args.Used))
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString(ent.Comp.Popup, ("target", ent.Owner), ("used", args.Used)), args.User, args.User);
        _audio.PlayPvs(ent.Comp.Sound, Transform(ent).Coordinates);
        QueueDel(ent);
    }

    private bool IsBlade(EntityUid used)
    {
        if (_tag.HasTag(used, KnifeTag) || _tool.HasQuality(used, SlicingQuality))
            return true;

        return TryComp<MeleeWeaponComponent>(used, out var melee) &&
               melee.Damage.DamageDict.TryGetValue(SlashDamage, out var slash) &&
               slash > 0;
    }
}

using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.XenoSliceApart;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.XenoSliceApart;

public sealed partial class CMUXenoSliceApartSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IPrototypeManager _prototype = default!;

    private static readonly ProtoId<DamageTypePrototype> BluntType = "Blunt";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUXenoSliceApartComponent, AttackedEvent>(OnAttacked);
    }

    private void OnAttacked(Entity<CMUXenoSliceApartComponent> ent, ref AttackedEvent args)
    {
        if (!HasComp<XenoComponent>(args.User) || TerminatingOrDeleted(ent))
            return;

        _popup.PopupEntity(Loc.GetString(ent.Comp.Popup, ("target", ent.Owner)), ent, args.User, PopupType.SmallCaution);
        _audio.PlayPvs(ent.Comp.Sound, Transform(ent).Coordinates);

        // Enough to clear any threshold, so Destructible spills the contents and drops the materials.
        var damage = new DamageSpecifier(_prototype.Index(BluntType), 100000);
        _damageable.TryChangeDamage(ent, damage, ignoreResistances: true, origin: args.User);
    }
}

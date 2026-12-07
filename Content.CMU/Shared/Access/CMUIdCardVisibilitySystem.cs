using Content.Shared.Access.Components;
using Content.Shared.Foldable;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Verbs;

namespace Content.Shared.CMU14.Access;

/// <summary>
///     Lets someone tuck away the ID card worn in their ID slot: it stays equipped, keeps its access and still shows on examine,
///     but is no longer drawn on them. Mirrors <see cref="UniformAccessories.CMUChevronVisibilitySystem"/>.
/// </summary>
public sealed partial class CMUIdCardVisibilitySystem : EntitySystem
{
    private const string IdSlot = "id";

    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedItemSystem _item = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<IdCardComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnGetVerbs(Entity<IdCardComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        // Dog tags already have their own show/hide (Foldable) toggle.
        if (!args.CanAccess ||
            !args.CanInteract ||
            HasComp<FoldableComponent>(ent) ||
            !_inventory.TryGetSlotEntity(args.User, IdSlot, out var worn) ||
            worn != ent.Owner)
        {
            return;
        }

        var hidden = IsHidden(ent);
        var card = ent.Owner;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(hidden ? "cmu-id-card-show-verb" : "cmu-id-card-hide-verb"),
            IconEntity = GetNetEntity(card),
            Act = () => SetHidden(card, !hidden),
        });
    }

    public bool IsHidden(EntityUid card)
    {
        return TryComp(card, out CMUIdCardSpriteHiddenComponent? comp) && comp.Hidden;
    }

    public void SetHidden(EntityUid card, bool hidden)
    {
        var comp = EnsureComp<CMUIdCardSpriteHiddenComponent>(card);
        if (comp.Hidden == hidden)
            return;

        comp.Hidden = hidden;
        Dirty(card, comp);
        _item.VisualsChanged(card);
    }
}

using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Network;

namespace Content.Shared.CMU14.Clothing.GlassesStrap;

public abstract partial class SharedCMUGlassesStrapSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] protected InventorySystem Inventory = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] protected SharedPopupSystem Popup = default!;

    // glasses can be worn in the mask slot as well as the eyes slot
    public static readonly string[] GlassesSlots = ["eyes", "mask"];

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUKnockOffGlassesComponent, InteractUsingEvent>(OnGlassesInteractUsing);
        SubscribeLocalEvent<CMUKnockOffGlassesComponent, GetVerbsEvent<Verb>>(OnGlassesGetVerbs);
        SubscribeLocalEvent<CMUKnockOffGlassesComponent, ExaminedEvent>(OnGlassesExamined);
        SubscribeLocalEvent<CMUGlassesStrapComponent, AfterInteractEvent>(OnStrapAfterInteract);
    }

    private void OnGlassesInteractUsing(Entity<CMUKnockOffGlassesComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !HasComp<CMUGlassesStrapComponent>(args.Used))
            return;

        args.Handled = TryAttach(ent, args.Used, args.User);
    }

    // used on a person (yourself included): strap the glasses they are wearing
    private void OnStrapAfterInteract(Entity<CMUGlassesStrapComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;

        if (HasComp<CMUKnockOffGlassesComponent>(target))
            return; // InteractUsing on the glasses already handles this

        if (!HasComp<InventoryComponent>(target))
            return;

        args.Handled = true;
        if (!TryGetWornGlasses(target, out var glasses))
        {
            Popup.PopupClient(Loc.GetString("cmu-glasses-strap-no-glasses", ("target", target)), target, args.User);
            return;
        }

        TryAttach(glasses.Value, ent, args.User);
    }

    /// <summary>
    ///     First pair of knock-off glasses worn in the eyes or mask slot, preferring an unstrapped pair.
    /// </summary>
    protected bool TryGetWornGlasses(EntityUid wearer, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Entity<CMUKnockOffGlassesComponent>? glasses, bool preferUnstrapped = true)
    {
        glasses = null;
        foreach (var slot in GlassesSlots)
        {
            if (!Inventory.TryGetSlotEntity(wearer, slot, out var worn) ||
                !TryComp(worn, out CMUKnockOffGlassesComponent? comp))
            {
                continue;
            }

            if (glasses == null || preferUnstrapped && glasses.Value.Comp.Strapped && !comp.Strapped)
                glasses = (worn.Value, comp);
        }

        return glasses != null;
    }

    private bool TryAttach(Entity<CMUKnockOffGlassesComponent> glasses, EntityUid strap, EntityUid user)
    {
        if (glasses.Comp.Strapped)
        {
            Popup.PopupClient(Loc.GetString("cmu-glasses-strap-already", ("glasses", glasses.Owner)), glasses, user);
            return true;
        }

        glasses.Comp.Strapped = true;
        Dirty(glasses);
        Popup.PopupClient(Loc.GetString("cmu-glasses-strap-attach", ("glasses", glasses.Owner)), glasses, user);
        PredictedQueueDel(strap);
        return true;
    }

    private void OnGlassesGetVerbs(Entity<CMUKnockOffGlassesComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!ent.Comp.Strapped || !args.CanAccess || !args.CanInteract || args.Hands == null)
            return;

        var user = args.User;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("cmu-glasses-strap-verb-remove"),
            Act = () => RemoveStrap(ent, user),
        });
    }

    private void RemoveStrap(Entity<CMUKnockOffGlassesComponent> ent, EntityUid user)
    {
        if (!ent.Comp.Strapped)
            return;

        ent.Comp.Strapped = false;
        Dirty(ent);
        Popup.PopupClient(Loc.GetString("cmu-glasses-strap-remove", ("glasses", ent.Owner)), ent, user);

        // spawning is not predicted; the server hands the strap back
        if (_net.IsClient)
            return;

        var strap = Spawn(ent.Comp.StrapPrototype, Transform(user).Coordinates);
        _hands.PickupOrDrop(user, strap);
    }

    private void OnGlassesExamined(Entity<CMUKnockOffGlassesComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Strapped)
            args.PushMarkup(Loc.GetString("cmu-glasses-strap-examine-strapped"));
    }
}

using Content.Client.Clothing;
using Content.Shared.Clothing;
using Content.Shared.CMU14.Access;
using Content.Shared.Item;

namespace Content.Client.CMU14.Access;

/// <summary>
///     Drops a hidden ID card's on-mob layers, and redraws the wearer when the hidden state arrives from the server.
/// </summary>
public sealed partial class CMUIdCardVisibilityVisualizerSystem : EntitySystem
{
    [Dependency] private SharedItemSystem _item = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUIdCardSpriteHiddenComponent, GetEquipmentVisualsEvent>(OnGetEquipmentVisuals,
            after: [typeof(ClientClothingSystem)]);
        SubscribeLocalEvent<CMUIdCardSpriteHiddenComponent, AfterAutoHandleStateEvent>(OnAfterState);
    }

    private void OnGetEquipmentVisuals(Entity<CMUIdCardSpriteHiddenComponent> ent, ref GetEquipmentVisualsEvent args)
    {
        if (ent.Comp.Hidden)
            args.Layers.Clear();
    }

    private void OnAfterState(Entity<CMUIdCardSpriteHiddenComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _item.VisualsChanged(ent);
    }
}

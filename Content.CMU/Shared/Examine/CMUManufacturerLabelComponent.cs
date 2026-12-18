using Content.Shared.Examine;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Examine;

/// <summary>
/// Shows who made the item when examined (CM13 /datum/element/corp_label).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUManufacturerLabelComponent : Component
{
    [DataField(required: true)]
    public LocId Manufacturer;

    [DataField]
    public Color Color = Color.Gold;
}

public sealed partial class CMUManufacturerLabelSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUManufacturerLabelComponent, ExaminedEvent>(OnExamined);
    }

    private void OnExamined(Entity<CMUManufacturerLabelComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("cmu-manufacturer-label",
            ("color", ent.Comp.Color.ToHex()),
            ("manufacturer", Loc.GetString(ent.Comp.Manufacturer))), -5);
    }
}

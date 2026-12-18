using Content.Shared.Item;
using Content.Shared.Popups;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>Stops anyone picking up an item that's burning in lava. Shared so the pickup isn't mispredicted.</summary>
public sealed partial class CMULavaBurningSystem : EntitySystem
{
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMULavaBurningComponent, GettingPickedUpAttemptEvent>(OnPickupAttempt);
    }

    private void OnPickupAttempt(Entity<CMULavaBurningComponent> ent, ref GettingPickedUpAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        args.Cancel();
        _popup.PopupEntity(Loc.GetString("cmu-charons-crucible-lava-item-pickup", ("item", ent.Owner)), args.User, args.User, PopupType.SmallCaution);
    }
}

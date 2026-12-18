using Content.Shared.Popups;
using Content.Shared.UserInterface;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.CharonsCrucible.Vigilance;

/// <summary>
///     On a dropship navigation console once its mothership (the LBV Vigilance) has set course for home: the dropship
///     can no longer launch, so it can't fly back up to a ship that's gone.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUVigilanceGroundedDropshipComponent : Component;

public sealed partial class CMUVigilanceGroundedSystem : EntitySystem
{
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUVigilanceGroundedDropshipComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
    }

    private void OnOpenAttempt(Entity<CMUVigilanceGroundedDropshipComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupClient(Loc.GetString("cmu-vigilance-dropship-grounded"), ent, args.User, PopupType.MediumCaution);
    }
}

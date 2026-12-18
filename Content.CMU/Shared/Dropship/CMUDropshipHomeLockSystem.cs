using Content.Shared.Popups;
using Content.Shared.UserInterface;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Dropship;

/// <summary>
///     On a dropship navigation console (the Remedy's): locked down whenever its dropship is away from a recall-only home
///     pad (<see cref="CMUDropshipRecallOnlyDestinationComponent"/>, the LBV Vigilance's hangar), so once it is down on
///     the planet only the ship's overwatch console can call it back. It unlocks when the dropship is home again.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUDropshipHomeLockComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Locked;

    [DataField]
    public LocId LockedPopup = "cmu-dropship-home-lock-locked";
}

public sealed partial class CMUDropshipHomeLockSystem : EntitySystem
{
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUDropshipHomeLockComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
    }

    private void OnOpenAttempt(Entity<CMUDropshipHomeLockComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || !ent.Comp.Locked)
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupClient(Loc.GetString(ent.Comp.LockedPopup), ent, args.User, PopupType.MediumCaution);
    }
}

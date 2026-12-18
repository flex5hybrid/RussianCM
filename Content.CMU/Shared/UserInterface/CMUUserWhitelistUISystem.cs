using Content.Shared.Ghost.Components;
using Content.Shared.Popups;
using Content.Shared.UserInterface;
using Content.Shared.Whitelist;

namespace Content.Shared.CMU14.UserInterface;

public sealed partial class CMUUserWhitelistUISystem : EntitySystem
{
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUUserWhitelistUIComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<CMUUserWhitelistUIComponent, BoundUserInterfaceMessageAttempt>(OnMessageAttempt);
    }

    public bool CanUse(Entity<CMUUserWhitelistUIComponent?> ent, EntityUid user)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return true;

        // Admin ghosts can still poke at it; ordinary observers can't open consoles in the first place.
        if (HasComp<GhostComponent>(user))
            return true;

        return _whitelist.IsWhitelistPass(ent.Comp.Whitelist, user);
    }

    private void OnOpenAttempt(Entity<CMUUserWhitelistUIComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || CanUse(ent.AsNullable(), args.User))
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupClient(Loc.GetString(ent.Comp.DeniedPopup), ent, args.User, PopupType.SmallCaution);
    }

    // Server-side backstop: a client that skips the open check still can't send the console anything.
    private void OnMessageAttempt(Entity<CMUUserWhitelistUIComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (!args.Cancelled && !CanUse(ent.AsNullable(), args.Actor))
            args.Cancel();
    }
}

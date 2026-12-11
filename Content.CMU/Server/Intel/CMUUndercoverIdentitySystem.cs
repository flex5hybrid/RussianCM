using Content.Shared.CMU14.Intel;
using Content.Shared.Popups;
using Content.Shared.Verbs;

namespace Content.Server.CMU14.Intel;

public sealed partial class CMUUndercoverIdentitySystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUUndercoverIdentityComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnGetVerbs(Entity<CMUUndercoverIdentityComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (args.User != ent.Owner || !args.CanInteract)
            return;

        var undercover = !ent.Comp.Undercover;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(undercover ? "cmu-identity-go-undercover" : "cmu-identity-end-cover"),
            Act = () =>
            {
                ent.Comp.Undercover = undercover;
                Dirty(ent);
                _popup.PopupEntity(Loc.GetString(undercover ? "cmu-identity-undercover" : "cmu-identity-on-duty"), ent, ent);
            },
        });
    }
}

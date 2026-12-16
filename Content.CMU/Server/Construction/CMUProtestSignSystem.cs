using System.Linq;
using Content.Shared._RMC14.Dialog;
using Content.Shared.CMU14.Construction;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.Construction;

[RegisterComponent]
public sealed partial class CMUProtestSignComponent : Component
{
    [DataField]
    public string Slogan = string.Empty;

    public TimeSpan NextShow;
}

public sealed partial class CMUProtestSignSystem : EntitySystem
{
    [Dependency] private DialogSystem _dialogs = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    private const int Limit = 60;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUProtestSignComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<CMUProtestSignComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<CMUProtestSignComponent, CMUSignTextEvent>(OnWrite);
    }

    private void OnUse(Entity<CMUProtestSignComponent> sign, ref UseInHandEvent args)
    {
        if (args.Handled || !_hands.IsHolding(args.User, sign.Owner))
            return;

        args.Handled = true;
        if (sign.Comp.Slogan.Length == 0)
        {
            Prompt(sign, args.User);
            return;
        }

        if (_timing.CurTime < sign.Comp.NextShow)
            return;

        sign.Comp.NextShow = _timing.CurTime + TimeSpan.FromSeconds(5);
        _popup.PopupEntity(Loc.GetString("cmu-sign-show", ("user", args.User),
            ("slogan", FormattedMessage.EscapeText(sign.Comp.Slogan))), args.User, PopupType.Medium);
    }

    private void OnVerbs(Entity<CMUProtestSignComponent> sign, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !_hands.IsHolding(user, sign.Owner))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("cmu-sign-write"),
            Act = () => Prompt(sign, user),
        });
    }

    private void Prompt(EntityUid sign, EntityUid user)
    {
        if (_hands.IsHolding(user, sign) && !HasComp<DialogComponent>(user))
            _dialogs.OpenInput(sign, user, Loc.GetString("cmu-sign-prompt"),
                new CMUSignTextEvent(GetNetEntity(user)), characterLimit: Limit, minCharacterLimit: 1, smartCheck: true);
    }

    private void OnWrite(Entity<CMUProtestSignComponent> sign, ref CMUSignTextEvent args)
    {
        var text = args.Message.Trim();
        if (text.Length is 0 or > Limit || text.Any(char.IsControl) ||
            !TryGetEntity(args.User, out var user) || user == null || !_hands.IsHolding(user.Value, sign.Owner))
            return;

        sign.Comp.Slogan = text;
    }
}

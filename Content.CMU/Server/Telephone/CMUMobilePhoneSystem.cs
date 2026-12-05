using Content.Server._RMC14.Telephone;
using Content.Server.Administration;
using Content.Shared._RMC14.Telephone;
using Content.Shared.ActionBlocker;
using Content.Shared.Audio;
using Content.Shared.CMU14.Telephone;
using Content.Shared.Hands;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Telephone;

public sealed partial class CMUMobilePhoneSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedAmbientSoundSystem _ambientSound = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private QuickDialogSystem _quickDialog = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private RMCTelephoneSystem _telephone = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUMobilePhoneComponent, GotEquippedHandEvent>(OnEquippedHand);
        SubscribeLocalEvent<CMUMobilePhoneComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<CMUMobilePhoneComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<RMCTelephoneRingEvent>(OnTelephoneRing);
    }

    private void OnTelephoneRing(ref RMCTelephoneRingEvent args)
    {
        if (!TryComp(args.Receiving, out CMUMobilePhoneComponent? mobile) ||
            !TryComp(args.Receiving, out RotaryPhoneComponent? phone))
            return;

        // Select both outcomes on every call so a prank never becomes the phone's normal ringtone.
        var sound = _random.Prob(mobile.PrankRingtoneChance) ? mobile.PrankRingtone : phone.ReceivingSound;
        if (sound == null)
            return;

        _ambientSound.SetSound(args.Receiving, sound);
        _ambientSound.SetVolume(args.Receiving, sound.Params.Volume);
    }

    private void OnEquippedHand(Entity<CMUMobilePhoneComponent> ent, ref GotEquippedHandEvent args)
    {
        if (ent.Comp.OwnerName != null)
            return;

        SetOwnerName(ent, Name(args.User));
    }

    private void OnUseInHand(Entity<CMUMobilePhoneComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || !TryComp(ent, out RotaryPhoneComponent? rotary))
            return;

        args.Handled = true;
        _telephone.CMUUseMobilePhone((ent, rotary), args.User);
    }

    private void OnGetVerbs(Entity<CMUMobilePhoneComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !TryComp(user, out ActorComponent? actor))
            return;

        var session = actor.PlayerSession;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("cmu-mobile-phone-rename-verb"),
            Act = () => _quickDialog.OpenDialog(session,
                Loc.GetString("cmu-mobile-phone-rename-title"),
                Loc.GetString("cmu-mobile-phone-rename-prompt"),
                (string name) => RenamePhone(ent, session, user, name)),
        });
    }

    private void RenamePhone(Entity<CMUMobilePhoneComponent> ent, ICommonSession session, EntityUid user, string name)
    {
        if (session.AttachedEntity != user || TerminatingOrDeleted(ent) ||
            !_actionBlocker.CanInteract(user, ent) || !_interaction.InRangeAndAccessible(user, ent.Owner))
            return;

        name = name.Trim();
        if (name.Length == 0 || name.Length > ent.Comp.MaxNameLength)
        {
            _popup.PopupEntity(Loc.GetString("cmu-mobile-phone-rename-invalid", ("max", ent.Comp.MaxNameLength)), user, user, PopupType.SmallCaution);
            return;
        }

        SetOwnerName(ent, name);
        _popup.PopupEntity(Loc.GetString("cmu-mobile-phone-renamed", ("name", Name(ent))), user, user);
    }

    public void SetOwnerName(Entity<CMUMobilePhoneComponent> ent, string ownerName)
    {
        ent.Comp.OwnerName = ownerName;
        Dirty(ent);
        _metaData.SetEntityName(ent, Loc.GetString("cmu-mobile-phone-name", ("owner", ownerName)));
    }
}

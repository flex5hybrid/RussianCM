using Content.Server.CMU14.Language;
using Content.Shared._RMC14.Dialog;
using Content.Shared._RMC14.Synth;
using Content.Shared.CMU14.Language;
using Content.Shared.CMU14.Roles;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Player;

namespace Content.Server.CMU14.Roles;

public sealed partial class CMUMobRecruitmentSystem : EntitySystem
{
    [Dependency] private DialogSystem _dialogs = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private FactionLanguageSystem _language = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    // Shared by all bosses in this round, including replacements.
    private const int Limit = 2;
    private int _recruited;

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _recruited = 0);
        SubscribeLocalEvent<HumanoidProfileComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
        SubscribeLocalEvent<HumanoidProfileComponent, CMUAcceptMobInviteEvent>(OnAccept);
    }

    private bool CanInvite(EntityUid boss, EntityUid target)
    {
        return boss != target && HasComp<CMUMobMemberComponent>(boss) &&
               TryComp(boss, out FactionLanguageLeaderComponent? leader) && leader.FactionTag == "Mob" &&
               !HasComp<CMUMobMemberComponent>(target) && !HasComp<SynthComponent>(target) &&
               HasComp<ActorComponent>(target) && _mobs.IsAlive(boss) && _mobs.IsAlive(target) &&
               _interaction.InRangeUnobstructed(boss, target);
    }

    private void OnVerbs(Entity<HumanoidProfileComponent> target, ref GetVerbsEvent<InteractionVerb> args)
    {
        var boss = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanInvite(boss, target))
            return;

        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("cmu-mob-invite", ("left", Limit - _recruited)),
            Disabled = _recruited >= Limit,
            Act = () =>
            {
                if (_recruited >= Limit || !CanInvite(boss, target) || HasComp<DialogComponent>(target))
                    return;

                _dialogs.OpenOptions(target.Owner, Loc.GetString("cmu-mob-title"),
                    new List<DialogOption>
                    {
                        new(Loc.GetString("cmu-mob-accept"), new CMUAcceptMobInviteEvent(GetNetEntity(boss))),
                        new(Loc.GetString("cmu-mob-decline")),
                    },
                    Loc.GetString("cmu-mob-invitation", ("boss", boss)), timeout: TimeSpan.FromSeconds(20));
            },
        });
    }

    private void OnAccept(Entity<HumanoidProfileComponent> target, ref CMUAcceptMobInviteEvent args)
    {
        if (!TryGetEntity(args.Boss, out var boss) || !CanInvite(boss.Value, target) || _recruited >= Limit)
        {
            _popup.PopupEntity(Loc.GetString("cmu-mob-expired"), target, target);
            return;
        }

        _recruited++;
        EnsureComp<CMUMobMemberComponent>(target);
        if (!HasComp<FactionLanguageMemberComponent>(target))
            _language.ApplyFactionLanguageToNewMember(target, "Mob");

        var message = Loc.GetString("cmu-mob-joined", ("member", target.Owner));
        _popup.PopupEntity(message, target, target);
        _popup.PopupEntity(message, target, boss.Value);
    }
}

using Content.Shared._RMC14.Cassette;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.Actions;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Network;

namespace Content.Shared.CMU14.Cassette;

/// <summary>
///     Toggles cassette autoplay and, on the server, starts the next song when the current one finishes.
///     Tape songs are played by the server, so only the server can see a song end; the toggle itself is predicted.
/// </summary>
public sealed partial class CMUCassetteAutoplaySystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedCassetteSystem _cassette = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUCassetteAutoplayComponent, GetItemActionsEvent>(OnGetItemActions);
        SubscribeLocalEvent<CMUCassetteAutoplayComponent, CMUCassetteAutoplayToggleActionEvent>(OnToggleAction);
        SubscribeLocalEvent<CMUCassetteAutoplayComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbsAlternative);
        SubscribeLocalEvent<CMUCassetteAutoplayComponent, ExaminedEvent>(OnExamined);
    }

    private void OnGetItemActions(Entity<CMUCassetteAutoplayComponent> ent, ref GetItemActionsEvent args)
    {
        // Same rules as the cassette player's own actions: only while worn in the player's slots.
        if (_net.IsClient)
            return;

        if (args.InHands || args.SlotFlags is not { } slots)
            return;

        if (!TryComp(ent, out CassettePlayerComponent? player) || (player.Slots & slots) != slots)
            return;

        args.AddAction(ref ent.Comp.ToggleAction, ent.Comp.ToggleActionId);
        _actions.SetToggled(ent.Comp.ToggleAction, ent.Comp.Enabled);
        Dirty(ent);
    }

    private void OnToggleAction(Entity<CMUCassetteAutoplayComponent> ent, ref CMUCassetteAutoplayToggleActionEvent args)
    {
        args.Handled = true;
        SetEnabled(ent, !ent.Comp.Enabled, args.Performer);
    }

    private void OnGetVerbsAlternative(Entity<CMUCassetteAutoplayComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || HasComp<XenoComponent>(args.User))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(ent.Comp.Enabled ? "cmu-cassette-autoplay-verb-off" : "cmu-cassette-autoplay-verb-on"),
            // Below the cassette player's "Eject tape" so alt-click still ejects.
            Priority = -1,
            Act = () => SetEnabled(ent, !ent.Comp.Enabled, user),
        });
    }

    private void OnExamined(Entity<CMUCassetteAutoplayComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString(ent.Comp.Enabled ? "cmu-cassette-autoplay-examine-on" : "cmu-cassette-autoplay-examine-off"));
    }

    public void SetEnabled(Entity<CMUCassetteAutoplayComponent> ent, bool enabled, EntityUid? user = null)
    {
        ent.Comp.Enabled = enabled;
        Dirty(ent);

        if (ent.Comp.ToggleAction is { } action)
            _actions.SetToggled(action, enabled);

        if (user != null)
        {
            var msg = Loc.GetString(enabled ? "cmu-cassette-autoplay-on" : "cmu-cassette-autoplay-off", ("player", ent.Owner));
            _popup.PopupClient(msg, ent, user.Value);
        }
    }

    /// <summary>
    ///     Forgets a deleted toggle action so its stale uid isn't networked.
    /// </summary>
    public void ClearDeletedAction(EntityUid action)
    {
        var query = EntityQueryEnumerator<CMUCassetteAutoplayComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.ToggleAction != action)
                continue;

            comp.ToggleAction = null;
            Dirty(uid, comp);
        }
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var query = EntityQueryEnumerator<CMUCassetteAutoplayComponent, CassettePlayerComponent>();
        while (query.MoveNext(out var uid, out var autoplay, out var player))
        {
            if (!autoplay.Enabled || !_cassette.CMUHasSongEnded((uid, player)))
                continue;

            // The player only plays while worn, so the wearer is its container's owner.
            if (!_container.TryGetContainingContainer((uid, null, null), out var container))
                continue;

            _cassette.CMUPlayNextSong((uid, player), container.Owner);
        }
    }
}

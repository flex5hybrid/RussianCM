using Content.Server.CMU14.Chat; // CMU14
using Content.Server.CMU14.Round.ColonyShift; // RuMC edit ColonyShift
using Content.Shared.Access.Systems; // RuMC edit ColonyShift
using Content.Shared.Popups; // RuMC edit ColonyShift
using Content.Server.Radio.EntitySystems;
using Content.Shared.CMU14;
using Content.Shared.Audio;
using Robust.Server.GameObjects; // RuMC edit ColonyShift
using Robust.Shared.Audio;
using Robust.Shared.Localization;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Comms;

public sealed partial class ColonyCommsConsoleSystem : EntitySystem
{
    [Dependency] private CMUApolloAnnouncementSystem _apollo = default!;
    [Dependency] private RadioSystem _radioSystem = default!;
    [Dependency] private SharedAmbientSoundSystem _ambientSound = default!;
    [Dependency] private AccessReaderSystem _accessReader = default!; // RuMC edit ColonyShift
    [Dependency] private ColonyRotationRuleSystem _rotation = default!; // RuMC edit ColonyShift
    [Dependency] private SharedPopupSystem _popup = default!; // RuMC edit ColonyShift
    [Dependency] private UserInterfaceSystem _ui = default!; // RuMC edit ColonyShift
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ColonyGarrisonLiaisonFundsSystem _funds = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ColonyCommsConsoleComponent, BoundUIOpenedEvent>(OnUiOpened);
        SubscribeLocalEvent<ColonyCommsConsoleComponent, ColonyCommsConsoleMessage>(OnMessageSent);
        SubscribeLocalEvent<ColonyCommsConsoleComponent, ColonyCommsConsoleSendMessageBuiMsg>(OnSendMessageBuiMsg);
        SubscribeLocalEvent<ColonyCommsConsoleComponent, ColonyCommsConsoleSirenBuiMsg>(OnSirenBuiMsg);
        SubscribeLocalEvent<ColonyCommsConsoleComponent, ColonyCommsConsoleTransportCallBuiMsg>(OnTransportCall); // RuMC edit ColonyShift
        SubscribeLocalEvent<ColonyCommsConsoleComponent, ColonyCommsConsoleTransportRecallBuiMsg>(OnTransportRecall); // RuMC edit ColonyShift
    }

    private void OnUiOpened(EntityUid uid, ColonyCommsConsoleComponent component, BoundUIOpenedEvent args)
    {
        if (args.UiKey is ColonyGarrisonLiaisonUi)
        {
            UpdateLiaisonState(uid, component);
            _funds.SendFunds(uid, args.Actor);
            return;
        }

        UpdateTransportUi(uid);
    }

    private void UpdateLiaisonState(EntityUid uid, ColonyCommsConsoleComponent component)
    {
        _ui.SetUiState(uid, ColonyGarrisonLiaisonUi.Key,
            new ColonyGarrisonLiaisonBuiState(component.MaxLength, component.NextSendAt, component.Cooldown));
    }

    // greenshift only, the rule pushes this whenever the transport changes phase. RuMC edit Start
    public void RefreshTransportUi()
    {
        var query = EntityQueryEnumerator<ColonyCommsConsoleComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_ui.IsUiOpen(uid, ColonyCommsConsoleUI.Key))
                UpdateTransportUi(uid);
        }
    }

    private void UpdateTransportUi(EntityUid uid)
    {
        _rotation.TryGetTransport(out var status, out var at, out var canCall, out var canRecall);
        _ui.SetUiState(uid, ColonyCommsConsoleUI.Key, new ColonyCommsConsoleBuiState(status, at, canCall, canRecall));
    }

    private void OnTransportCall(EntityUid uid, ColonyCommsConsoleComponent component, ColonyCommsConsoleTransportCallBuiMsg args)
    {
        if (!_accessReader.IsAllowed(args.Actor, uid))
        {
            _popup.PopupEntity(Loc.GetString("colony-rotation-access-denied"), uid, args.Actor);
            return;
        }

        if (!_rotation.TryCall(out var reason) && reason != null)
            _popup.PopupEntity(reason, uid, args.Actor);

        UpdateTransportUi(uid);
    }
    // greenshift only, the rule pushes this whenever the transport changes phase. RuMC edit End

    private void OnTransportRecall(EntityUid uid, ColonyCommsConsoleComponent component, ColonyCommsConsoleTransportRecallBuiMsg args)
    {
        if (!_accessReader.IsAllowed(args.Actor, uid))
        {
            _popup.PopupEntity(Loc.GetString("colony-rotation-access-denied"), uid, args.Actor);
            return;
        }

        if (!_rotation.TryRecall(out var reason) && reason != null)
            _popup.PopupEntity(reason, uid, args.Actor);

        UpdateTransportUi(uid);
    }

    private void OnMessageSent(EntityUid uid, ColonyCommsConsoleComponent component, ColonyCommsConsoleMessage args)
    {
        BroadcastColonyAlert(uid, args.Message, title: component.AnnouncementTitle);
    }

    public void BroadcastColonyAlert(EntityUid source, string message, bool apollo = false, LocId? title = null)
    {
        var sender = Loc.GetString(title?.Id ?? "colony-comms-console-announcement-title");
        var sound = new SoundPathSpecifier("/Audio/Announcements/announce.ogg");
        if (apollo)
        {
            _radioSystem.SendRadioMessage(source, message, "colonyAlert", source, _apollo.BroadcastLanguage(source, "colony"));
            _apollo.AnnounceColony(message, sender, sound, source);
            return;
        }

        _radioSystem.SendRadioMessage(source, message, "colonyAlert", source);
        _apollo.AnnounceColony(message, sender, sound, source);
    }

    private void OnSendMessageBuiMsg(EntityUid uid, ColonyCommsConsoleComponent component, ColonyCommsConsoleSendMessageBuiMsg args)
    {
        var message = args.Message?.Trim();
        if (string.IsNullOrEmpty(message))
            return;

        if (component.MaxLength > 0 && message.Length > component.MaxLength)
            message = message[..component.MaxLength];

        var time = _timing.CurTime;
        if (component.Cooldown > TimeSpan.Zero)
        {
            if (time < component.NextSendAt)
            {
                var seconds = (int) Math.Ceiling((component.NextSendAt - time).TotalSeconds);
                _popup.PopupEntity(Loc.GetString("colony-garrison-liaison-cooldown", ("seconds", seconds)), uid, args.Actor);
                return;
            }

            component.NextSendAt = time + component.Cooldown;
            UpdateLiaisonState(uid, component);
        }

        RaiseLocalEvent(uid, new ColonyCommsConsoleMessage(message), false);
    }

    private void OnSirenBuiMsg(EntityUid uid, ColonyCommsConsoleComponent component, ColonyCommsConsoleSirenBuiMsg args)
    {
        var sirenActive = !component.SirenActive;
        var sirenQuery = AllEntityQuery<ColonySirenComponent>();
        while (sirenQuery.MoveNext(out var sirenUid, out _))
        {
            if (sirenActive)
            {
                if (!HasComp<AmbientSoundComponent>(sirenUid))
                {
                    var ambient = AddComp<AmbientSoundComponent>(sirenUid);
                    _ambientSound.SetSound(sirenUid, new SoundPathSpecifier("/Audio/CMU14/Machines/ColonySiren.ogg"), ambient);
                    _ambientSound.SetRange(sirenUid, 48f, ambient);
                    _ambientSound.SetVolume(sirenUid, -1f, ambient);
                    _ambientSound.SetAmbience(sirenUid, true, ambient);
                }
                else if (TryComp<AmbientSoundComponent>(sirenUid, out var ambient))
                    _ambientSound.SetVolume(sirenUid, -2f, ambient);
            }
            else if (TryComp<AmbientSoundComponent>(sirenUid, out var ambient))
                _ambientSound.SetVolume(sirenUid, -999f, ambient); // mute
        }
        // Persist state on console (even when there's no siren comps)
        component.SirenActive = sirenActive;
    }
}

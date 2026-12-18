using System.Linq;
using System.Numerics;
using Content.Server.Chat.Managers;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Rules;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Content.Shared.CMU14.Cmtv;
using Content.Shared.CMU14.Mobs;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Verbs;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Cmtv;

public sealed partial class CmtvSystem : EntitySystem
{
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private UserDbDataManager _users = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private RMCPlanetSystem _planet = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedEyeSystem _eyes = default!;

    private static readonly TimeSpan ActivityWindow = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Notice = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan OptOut = TimeSpan.FromMinutes(5);
    private readonly Dictionary<NetUserId, TimeSpan> _optOutUntil = new();
    private readonly record struct Subject(ICommonSession Session, EntityUid Body);
    private Subject? _camera, _pending, _live;
    private TimeSpan _switchAt, _holdUntil, _requestedHold, _nextPoll;
    private bool _hijacked;
    private bool _hadGhostHearing, _originalFov;
    private EntityCoordinates _standbyPosition;
    private EntityUid? _originalTarget;
    private Vector2 _originalOffset;
    private Guid? _cameraId;
    private string _url = "";

    public override void Initialize()
    {
        SubscribeLocalEvent<InputMoverComponent, MoveEvent>(OnMove);
        SubscribeLocalEvent<EntitySpokeEvent>(ev => MarkActive(ev.Source));
        SubscribeLocalEvent<CMUMobDamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeNetworkEvent<CmtvHandoffEvent>((_, args) => Handoff(args.SenderSession));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ResetRound());
        Subs.CVar(_config, CCVars.CmtvCamera, value =>
        {
            StopCamera();
            _cameraId = Guid.TryParse(value, out var id) ? id : null;
        }, true);
        Subs.CVar(_config, CCVars.CmtvStreamUrl, value =>
        {
            StopCamera();
            _url = Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                ? uri.AbsoluteUri : "";
        }, true);
        InitializeHighlights();
    }

    public bool IsCameraAccount(NetUserId id) => _url.Length != 0 && _cameraId == id.UserId;

    private void OnMove(Entity<InputMoverComponent> ent, ref MoveEvent args)
    {
        if (_camera != null && args.OldPosition != args.NewPosition &&
            ent.Comp.HasDirectionalMovement)
            MarkActive(ent.Owner);
    }

    private void OnDamage(ref CMUMobDamageChangedEvent ev)
    {
        var victim = ev.Mob.Owner;
        var args = ev.Args;
        if (_camera != null && args.DamageIncreased && args.Origin is { } attacker && victim != attacker)
            MarkActive(attacker, true);
    }

    private void MarkActive(EntityUid uid, bool combat = false)
    {
        if (_camera == null || !HasComp<ActorComponent>(uid) || !HasComp<MobStateComponent>(uid))
            return;
        var activity = EnsureComp<CmtvActivityComponent>(uid);
        activity.LastActive = _time.CurTime;
        if (combat)
            activity.LastCombat = _time.CurTime;
    }

    private bool Eligible(Subject subject) =>
        subject.Session.Status == SessionStatus.InGame && subject.Session.AttachedEntity == subject.Body &&
        subject.Session.UserId.UserId != _cameraId && !TerminatingOrDeleted(subject.Body) &&
        TryComp<MobStateComponent>(subject.Body, out var state) && state.CurrentState != MobState.Dead &&
        HasComp<EyeComponent>(subject.Body) && Transform(subject.Body).MapUid != null && !_containers.IsEntityOrParentInContainer(subject.Body) &&
        _optOutUntil.GetValueOrDefault(subject.Session.UserId) <= _time.CurTime;

    // Lowest score wins. Zero is reserved for a player who is currently ineligible.
    private int Priority(Subject subject)
    {
        if (!Eligible(subject) || !TryComp<CmtvActivityComponent>(subject.Body, out var activity) ||
            _time.CurTime - activity.LastActive > ActivityWindow)
            return 0;
        if (activity.LastCombat is { } combat && _time.CurTime - combat <= ActivityWindow)
            return 1;
        return _hijacked || _planet.IsOnPlanetLevel(Transform(subject.Body)) ? 2 : 3;
    }

    private List<Subject> Candidates(bool bestOnly, Subject? exclude = null)
    {
        var list = new List<Subject>();
        var best = int.MaxValue;
        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is not { } body)
                continue;
            var subject = new Subject(session, body);
            var score = Priority(subject);
            if (score == 0 || subject == exclude || bestOnly && score > best)
                continue;
            if (bestOnly && score < best)
            {
                list.Clear();
                best = score;
            }
            list.Add(subject);
        }
        return list;
    }

    public override void Update(float frameTime)
    {
        if (_cameraId == null || _url.Length == 0 || _time.CurTime < _nextPoll)
            return;
        _nextPoll = _time.CurTime + TimeSpan.FromSeconds(0.5);
        if (_ticker.RunLevel != GameRunLevel.InRound ||
            !_players.TryGetSessionById(new NetUserId(_cameraId.Value), out var session) ||
            session.Status != SessionStatus.InGame)
        {
            StopCamera();
            return;
        }

        if (_camera is { } old && (old.Session != session || old.Body != session.AttachedEntity))
            StopCamera();
        if (session.AttachedEntity == null && _ticker.PlayerGameStatuses.TryGetValue(session.UserId, out var status) &&
            status != PlayerGameStatus.JoinedGame && _users.IsLoadComplete(session))
            _ticker.JoinAsObserver(session);
        if (session.AttachedEntity is not { } ghost || !HasComp<GhostComponent>(ghost))
            return;

        if (_camera == null)
        {
            if (!TryComp<EyeComponent>(ghost, out var eye))
                return;
            _camera = new Subject(session, ghost);
            _standbyPosition = Transform(ghost).Coordinates;
            _originalFov = eye.DrawFov;
            _originalOffset = eye.Offset;
            _originalTarget = eye.Target;
            _hadGhostHearing = HasComp<GhostHearingComponent>(ghost);
            RemComp<GhostHearingComponent>(ghost);
            Display(_camera, CmtvDisplay.Standby);
        }
        if (UpdateHighlight())
            return;
        if (_live is { } live)
        {
            if (!Eligible(live))
                ClearLive();
            else
                Aim(live.Body);
        }

        if (_pending is { } pending)
        {
            if (!Eligible(pending))
                ClearPending();
            else if (_time.CurTime >= _switchAt)
            {
                ClearLive();
                _live = pending;
                _pending = null;
                _holdUntil = _time.CurTime + _requestedHold;
                Aim(pending.Body);
                Display(_camera, CmtvDisplay.Broadcast, Name(pending.Body));
                Display(_live, CmtvDisplay.OnAir, _url);
            }
            return;
        }

        if (_live != null && _time.CurTime < _holdUntil)
            return;
        var best = Candidates(true, _live);
        if (best.Count == 0)
            return;
        if (_live is { } current)
        {
            var rank = Priority(current);
            if (rank != 0 && rank <= Priority(best[0]))
                return;
        }
        Offer(_random.Pick(best), ActivityWindow);
    }

    private void Aim(EntityUid body)
    {
        if (_camera is not { } camera || !TryComp<EyeComponent>(body, out var source))
            return;
        var view = source.Target is { } remote && !TerminatingOrDeleted(remote) ? remote : body;
        _eyes.SetTarget(camera.Body, view);
        _eyes.SetOffset(camera.Body, source.Offset);
        _eyes.SetDrawFov(camera.Body, source.DrawFov);
        _eyes.SetVisibilityMask(camera.Body, source.VisibilityMask);
        // Audio is spatialized at the observer. Use grid coordinates so deleting
        // a target cannot recursively delete the camera.
        var location = _transform.GetMapCoordinates(view);
        if (location.MapId != MapId.Nullspace)
            _transform.SetMapCoordinates(camera.Body, location);
    }

    private void Offer(Subject subject, TimeSpan hold)
    {
        ClearPending();
        _pending = subject;
        _requestedHold = hold;
        _switchAt = _time.CurTime + Notice;
        Display(subject, CmtvDisplay.Offered, _url);
        _chat.DispatchServerMessage(subject.Session, Loc.GetString("cmu-cmtv-notice", ("url", _url)));
    }

    private void Display(Subject? recipient, CmtvDisplay mode, string text = "")
    {
        if (recipient is { } who && who.Session.Status == SessionStatus.InGame && Exists(who.Body))
            RaiseNetworkEvent(new CmtvDisplayEvent(GetNetEntity(who.Body), mode, text), who.Session);
    }

    private void ClearPending()
    {
        Display(_pending, CmtvDisplay.Off);
        _pending = null;
    }

    private void ClearLive()
    {
        Display(_live, CmtvDisplay.Off);
        _live = null;
        if (_camera is not { } camera || TerminatingOrDeleted(camera.Body))
            return;
        _eyes.SetTarget(camera.Body, null);
        _eyes.SetOffset(camera.Body, Vector2.Zero);
        if (_standbyPosition.IsValid(EntityManager) && !TerminatingOrDeleted(_standbyPosition.EntityId))
            _transform.SetCoordinates(camera.Body, _standbyPosition);
        Display(camera, CmtvDisplay.Standby);
    }

    private void StopCamera()
    {
        if (_camera == null)
            return;
        ClearPending();
        ClearLive();
        if (_camera is { } camera && !TerminatingOrDeleted(camera.Body))
        {
            _eyes.SetTarget(camera.Body, _originalTarget is { } target && !TerminatingOrDeleted(target) ? target : null);
            _eyes.SetOffset(camera.Body, _originalOffset);
            _eyes.SetDrawFov(camera.Body, _originalFov);
            _eyes.RefreshVisibilityMask(camera.Body);
            if (_hadGhostHearing)
                EnsureComp<GhostHearingComponent>(camera.Body);
        }
        Display(_camera, CmtvDisplay.Off);
        _camera = null;
        _highlightUntil = default;
        _resumeAfterHighlight = null;
    }

    private void ResetRound()
    {
        StopCamera();
        _hijacked = false;
        _hijackShip = null;
        foreach (var (user, _) in _optOutUntil.Where(entry => entry.Value <= _time.CurTime).ToArray())
            _optOutUntil.Remove(user);
        _nextPoll = default;
        ResetCommands();
    }

    public bool Handoff(ICommonSession session)
    {
        if (session.AttachedEntity is not { } body)
            return false;
        var subject = new Subject(session, body);
        if (subject != _pending && subject != _live)
            return false;
        _optOutUntil[session.UserId] = _time.CurTime + OptOut;
        if (subject == _pending)
            ClearPending();
        if (subject == _live)
            ClearLive();
        _chat.DispatchServerMessage(session, Loc.GetString("cmu-cmtv-opted-out"));
        return true;
    }

    private void OnVerbs(GetVerbsEvent<AlternativeVerb> ev)
    {
        if (ev.User == ev.Target && (ev.User == _live?.Body || ev.User == _pending?.Body))
            ev.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("cmu-cmtv-handoff"),
                Act = () => { if (TryComp<ActorComponent>(ev.User, out var actor)) Handoff(actor.PlayerSession); } });
    }
}

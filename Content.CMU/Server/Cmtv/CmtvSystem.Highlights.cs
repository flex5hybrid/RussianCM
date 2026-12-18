using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Dropship.FireMission;
using Content.Shared._RMC14.OrbitalCannon;
using Content.Shared._RMC14.Xenonids.Screech;
using Content.Shared._RMC14.Xenonids.Word;
using Content.Shared.CMU14.Cmtv;
using Content.Shared.Mobs;
using Robust.Shared.Map;

namespace Content.Server.CMU14.Cmtv;

public sealed partial class CmtvSystem
{
    private TimeSpan _highlightUntil;
    private EntityUid? _hijackShip;
    private Subject? _resumeAfterHighlight;
    private TimeSpan _resumeHold;
    private readonly HashSet<EntityUid> _shownMissions = new();

    private void InitializeHighlights()
    {
        SubscribeLocalEvent<DropshipHijackStartEvent>((ref DropshipHijackStartEvent ev) =>
        {
            _hijacked = true;
            _hijackShip = ev.Dropship;
            if (_camera != null && _hijackShip is { } ship)
                ShowHighlight(_transform.GetMapCoordinates(ship), "cmu-cmtv-hijack", 20);
        });
        SubscribeLocalEvent<DropshipHijackLandedEvent>((ref DropshipHijackLandedEvent ev) =>
        {
            if (_camera != null && _hijackShip is { } ship && !TerminatingOrDeleted(ship))
                ShowHighlight(_transform.GetMapCoordinates(ship), "cmu-cmtv-impact", 40);
        });
        SubscribeLocalEvent<TransformComponent, OrbitalBombardmentFireEvent>(
            (EntityUid _, TransformComponent _, ref OrbitalBombardmentFireEvent ev) =>
                ShowHighlight(ev.Coordinates, "cmu-cmtv-orbital", 40));
        SubscribeLocalEvent<XenoWordQueenComponent, XenoScreechActionEvent>(
            (Entity<XenoWordQueenComponent> queen, ref XenoScreechActionEvent ev) =>
            {
                if (ev.Handled && _camera != null)
                    ShowHighlight(_transform.GetMapCoordinates(queen.Owner), "cmu-cmtv-screech", 10);
            }, after: [typeof(XenoScreechSystem)]);
        SubscribeLocalEvent<MobStateChangedEvent>(ev =>
        {
            if (ev.NewMobState == MobState.Dead && _camera != null && HasComp<XenoWordQueenComponent>(ev.Target))
                ShowHighlight(_transform.GetMapCoordinates(ev.Target), "cmu-cmtv-queen-death", 20);
        });
        SubscribeLocalEvent<ActiveFireMissionComponent, ComponentShutdown>(
            (uid, _, ref _) => _shownMissions.Remove(uid));
    }

    private bool UpdateHighlight()
    {
        var missions = EntityQueryEnumerator<ActiveFireMissionComponent>();
        while (missions.MoveNext(out var uid, out var mission))
        {
            if (mission.CurrentPhase == FireMissionPhase.Approaching &&
                _time.CurTime >= mission.StartTime + mission.StartDelay + mission.WarningDuration - TimeSpan.FromSeconds(1) &&
                _shownMissions.Add(uid))
                ShowHighlight(_transform.ToMapCoordinates(mission.TargetCoordinates.Offset(mission.Offset)), "cmu-cmtv-firemission", 20);
        }
        if (_highlightUntil > _time.CurTime)
            return true;
        if (_highlightUntil != default)
        {
            _highlightUntil = default;
            ClearLive();
            if (_resumeAfterHighlight is { } resume && Eligible(resume))
                Offer(resume, _resumeHold);
            _resumeAfterHighlight = null;
        }
        return false;
    }

    private void ShowHighlight(MapCoordinates location, string caption, int seconds)
    {
        if (_camera is not { } camera || TerminatingOrDeleted(camera.Body) || location.MapId == MapId.Nullspace)
            return;
        if (_highlightUntil == default)
        {
            _resumeAfterHighlight = _pending ?? (_time.CurTime < _holdUntil ? _live : null);
            _resumeHold = _pending != null ? _requestedHold : _holdUntil - _time.CurTime;
        }
        ClearPending();
        ClearLive();
        _eyes.SetVisibilityMask(camera.Body, EyeComponent.DefaultVisibilityMask);
        _eyes.SetDrawFov(camera.Body, false);
        _transform.SetMapCoordinates(camera.Body, location);
        _highlightUntil = _time.CurTime + TimeSpan.FromSeconds(seconds);
        Display(camera, CmtvDisplay.Broadcast, Loc.GetString(caption));
    }
}

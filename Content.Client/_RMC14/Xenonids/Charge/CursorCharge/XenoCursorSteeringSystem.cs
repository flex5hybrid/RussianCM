// Content.Client/_RMC14/Xenonids/Charge/CursorCharge/XenoCursorSteeringClientSystem.cs

using System.Numerics;
using Content.Shared._RMC14.Xenonids.Charge.CursorCharge;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing; // CMU14

namespace Content.Client._RMC14.Xenonids.Charge.CursorCharge;

public sealed partial class XenoCursorSteeringSystem : EntitySystem
{
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    // CMU14: steering samples are independent of render FPS.
    [Dependency] private IGameTiming _timing = default!;
    private Angle? _lastSentAngle;
    private TimeSpan _nextSample;
    private XenoCursorSteeringOverlay? _overlay;
    // CMU14: public Vector2 CursorWorldPosition { get; private set; } Unused outside steering.

    private const float MinCursorDistanceSq = 0.01f; // ~0.1 units from player
    private const float MinAngleDeltaRadians = 0.02f;

    public override void Initialize()
    {
        SubscribeLocalEvent<XenoChargerComponent, LocalPlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<XenoChargerComponent, LocalPlayerDetachedEvent>(OnDetached);
    }

    private void OnAttached(Entity<XenoChargerComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        _lastSentAngle = default;
        _overlay = new XenoCursorSteeringOverlay(EntityManager);
        _overlayManager.AddOverlay(_overlay);
    }

    private void OnDetached(Entity<XenoChargerComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        _lastSentAngle = default;
        if (_overlay != null)
        {
            _overlayManager.RemoveOverlay(_overlay);
            _overlay = null;
        }
    }

    // CMU14 method
    public NetCoordinates? GetCursorAim()
    {
        var aim = GetCursorCoordinates();
        return aim.MapId != MapId.Nullspace ? GetNetCoordinates(_transform.ToCoordinates(aim)) : null;
    }

    // CMU14 method
    private MapCoordinates GetCursorCoordinates()
        => _eye.PixelToMap(_input.MouseScreenPosition);

    // CMU14 method: send the latest course at most once per simulation tick interval.
    public override void FrameUpdate(float frameTime)
    {
        if (_player.LocalEntity is not { } controlled
            || !TryComp(controlled, out XenoChargerStateComponent? state)
            || state.MoveState != XenoChargerMoveState.Charging)
        {
            _lastSentAngle = null;
            _nextSample = default;
            return;
        }

        var now = _timing.RealTime;
        if (now < _nextSample)
            return;

        _nextSample = now + _timing.TickPeriod;
        var cursor = GetCursorCoordinates();
        var origin = _transform.GetMapCoordinates(controlled);
        if (cursor.MapId == MapId.Nullspace || cursor.MapId != origin.MapId)
            return;

        var diff = cursor.Position - origin.Position;
        if (diff.LengthSquared() < MinCursorDistanceSq)
            return;

        var heading = diff.ToAngle();
        if (_lastSentAngle is { } last && Math.Abs(Angle.ShortestDistance(last, heading).Theta) < MinAngleDeltaRadians)
            return;

        _lastSentAngle = heading;
        RaiseNetworkEvent(new XenoCursorSteeringMessage { CursorWorldPosition = cursor.Position });
    }
}

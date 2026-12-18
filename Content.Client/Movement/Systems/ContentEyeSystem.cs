using System.Numerics;
using Content.Shared.CCVar;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;

namespace Content.Client.Movement.Systems;

public sealed partial class ContentEyeSystem : SharedContentEyeSystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    private bool _viewedOnly; // CMU14: client eye update limited to viewed eyes

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, CCVars.CMUClientEyeUpdateViewedOnly, v => _viewedOnly = v, true);
    }

    /// <summary>
    /// With <see cref="CCVars.CMUClientEyeUpdateViewedOnly"/>, only the local player's eye and the rendered eye get
    /// their offset and rotation recomputed; other eyes keep their last values.
    /// </summary>
    private bool ShouldUpdate(EntityUid uid, EyeComponent eye)
    {
        return !_viewedOnly || uid == _player.LocalEntity || eye.Eye == _eyeManager.CurrentEye;
    }

    public void RequestZoom(EntityUid uid, Vector2 zoom, bool ignoreLimit, bool scalePvs, ContentEyeComponent? content = null)
    {
        if (!Resolve(uid, ref content, false))
            return;

        RaisePredictiveEvent(new RequestTargetZoomEvent()
        {
            TargetZoom = zoom,
            IgnoreLimit = ignoreLimit,
        });

        if (scalePvs)
            RequestPvsScale(Math.Max(zoom.X, zoom.Y));
    }

    public void RequestPvsScale(float scale)
    {
        RaiseNetworkEvent(new RequestPvsScaleEvent(scale));
    }

    public void RequestToggleFov()
    {
        if (_player.LocalEntity is { } player)
            RequestToggleFov(player);
    }

    public void RequestToggleFov(EntityUid uid, EyeComponent? eye = null)
    {
        if (Resolve(uid, ref eye, false))
            RequestEye(!eye.DrawFov, eye.DrawLight);
    }

    public void RequestToggleLight(EntityUid uid, EyeComponent? eye = null)
    {
        if (Resolve(uid, ref eye, false))
            RequestEye(eye.DrawFov, !eye.DrawLight);
    }


    public void RequestEye(bool drawFov, bool drawLight)
    {
        RaisePredictiveEvent(new RequestEyeEvent(drawFov, drawLight));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        var eyeEntities = AllEntityQuery<ContentEyeComponent, EyeComponent, MetaDataComponent>();
        while (eyeEntities.MoveNext(out var entity, out _, out var eyeComponent, out var metadata))
        {
            // Retained PVS history cannot supply a visible camera until it re-enters view.
            if ((metadata.Flags & MetaDataFlags.Detached) != 0 || !ShouldUpdate(entity, eyeComponent)) // CMU14
                continue;
            UpdateEyeOffset((entity, eyeComponent));
            UpdateEyeRotation((entity, eyeComponent));
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        // TODO: Ideally we wouldn't want this to run in both FrameUpdate and Update, but we kind of have to since the visual update happens in FrameUpdate, but interaction update happens in Update. It's a workaround and a better solution should be found.
        var eyeEntities = AllEntityQuery<ContentEyeComponent, EyeComponent, MetaDataComponent>();
        while (eyeEntities.MoveNext(out var entity, out _, out var eyeComponent, out var metadata))
        {
            if ((metadata.Flags & MetaDataFlags.Detached) != 0 || !ShouldUpdate(entity, eyeComponent)) // CMU14
                continue;
            UpdateEyeOffset((entity, eyeComponent));
        }
    }
}

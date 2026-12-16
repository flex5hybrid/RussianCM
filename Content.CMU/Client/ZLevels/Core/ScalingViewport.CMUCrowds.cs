using Content.Client.CMU14.ZLevels.Core;
using Content.Shared.Mobs.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    [Dependency] private IEyeManager _cmuEyes = default!;
    private MapId _crowdMap;
    private int _previousCrowdMode;
    private TimeSpan _nextCrowdSample;
    private TimeSpan _lastCrowd;
    private int _slowSamples;
    private bool _oneToOne;
    private int _requestedScale;

    // Only change the internal target. Eye zoom, logical viewport size, HUD scale and
    // the screen-to-world transform continue to use the same world-space rectangle.
    private void RefreshCrowdScale()
    {
        if (!RenderZLevels || !ReferenceEquals(_cmuEyes.MainViewport, this))
            return;

        var mode = _cfg.GetCVar(CMUZRenderSettings.CrowdScale);
        var map = _eye?.Position.MapId ?? MapId.Nullspace;
        var now = _timing.RealTime;
        if (mode != 1 || mode != _previousCrowdMode || map != _crowdMap || map == MapId.Nullspace)
        {
            _previousCrowdMode = mode;
            _crowdMap = map;
            _slowSamples = 0;
            _nextCrowdSample = now + TimeSpan.FromMilliseconds(500);
            _lastCrowd = TimeSpan.Zero;
            SetCrowdScale(mode == 2);
            return;
        }

        if (_requestedScale <= 1 || _viewport == null || now < _nextCrowdSample)
            return;

        _nextCrowdSample = now + TimeSpan.FromMilliseconds(500);
        // Require two consecutive slow samples with a crowd. Don't immediately upscale
        // when reducing fill rate solves the slowdown or the target will oscillate.
        if (!_oneToOne && _timing.RealFrameTimeAvg.TotalMilliseconds < 20)
        {
            _slowSamples = 0;
            return;
        }

        if (HasCrowd(_viewport, map, _oneToOne ? 8 : 12))
        {
            _lastCrowd = now;
            if (!_oneToOne && ++_slowSamples >= 2)
                SetCrowdScale(true);
        }
        else
        {
            _slowSamples = 0;
            if (_oneToOne && now - _lastCrowd >= TimeSpan.FromSeconds(3))
                SetCrowdScale(false);
        }
    }

    private bool HasCrowd(IClydeViewport viewport, MapId map, int needed)
    {
        if (!TryGetViewportWorldAabb(viewport, out var view))
            return false;

        var mobs = _entityManager.EntityQueryEnumerator<MobStateComponent, TransformComponent, SpriteComponent>();
        var transform = _transform;
        while (mobs.MoveNext(out _, out _, out var xform, out var sprite))
        {
            if (xform.MapID != map || !sprite.Visible || sprite.ContainerOccluded ||
                !view.Contains(transform.GetWorldPosition(xform)))
                continue;
            if (--needed == 0)
                return true;
        }
        return false;
    }

    private void SetCrowdScale(bool active)
    {
        if (_oneToOne == active)
            return;

        _oneToOne = active;
        if (_requestedScale > 1 && _viewport != null)
            InvalidateViewport();
    }
}

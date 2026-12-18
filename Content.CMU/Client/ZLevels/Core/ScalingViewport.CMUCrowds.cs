using Content.Client.CMU14.ZLevels.Core;
using Content.Shared.Mobs.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Map;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    [Dependency] private IEyeManager _cmuEyes = default!;
    private MapId _crowdMap;
    private IEye? _crowdEye;
    private int _previousCrowdMode;
    private TimeSpan _nextCrowdSample;
    private TimeSpan _crowdSettledAt;
    private TimeSpan _lastCrowd;
    private int _sampleFrames;
    private int _slowFrames;
    private int _slowSamples;
    private bool _oneToOne;
    private int _requestedScale;

    // Only change the internal target. Eye zoom, logical viewport size, HUD scale and
    // the screen-to-world transform continue to use the same world-space rectangle.
    private void RefreshCrowdScale()
    {
        if (!RenderZLevels || !ReferenceEquals(_cmuEyes.MainViewport, this))
        {
            _crowdEye = null;
            SetCrowdScale(false);
            return;
        }

        var mode = _cfg.GetCVar(CMUZRenderSettings.CrowdScale);
        var map = _eye?.Position.MapId ?? MapId.Nullspace;
        var now = _timing.FrameStartTime;
        if (mode != _previousCrowdMode || map != _crowdMap || !ReferenceEquals(_crowdEye, _eye))
        {
            _previousCrowdMode = mode;
            _crowdMap = map;
            _crowdEye = _eye;
            _slowSamples = _sampleFrames = _slowFrames = 0;
            _crowdSettledAt = now + TimeSpan.FromMilliseconds(500);
            _nextCrowdSample = _crowdSettledAt + TimeSpan.FromMilliseconds(500);
            _lastCrowd = TimeSpan.Zero;
            SetCrowdScale(mode == 2);
            return;
        }

        if (mode != 1 || map == MapId.Nullspace || _requestedScale <= 1 || _viewport == null ||
            now - _timing.RealFrameTime < _crowdSettledAt)
            return;

        // The engine's rolling average spans maps. Only count frames wholly on the
        // current floor, and don't let a single loading stall trigger a resolution drop.
        _sampleFrames++;
        if (_timing.RealFrameTime >= TimeSpan.FromMilliseconds(20))
            _slowFrames++;
        if (now < _nextCrowdSample)
            return;

        _nextCrowdSample = now + TimeSpan.FromMilliseconds(500);
        var slow = _slowFrames >= 2 && _slowFrames * 2 >= _sampleFrames;
        _sampleFrames = _slowFrames = 0;
        // Require two consecutive slow samples with a crowd. Don't immediately upscale
        // when reducing fill rate solves the slowdown or the target will oscillate.
        if (!_oneToOne && !slow)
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

using System.Numerics;
using System.Collections.Generic;
using System.Diagnostics;
using Content.Client.Examine;
using Content.Shared.CMU14.ZLevels;
using Content.Client.CMU14.ZLevels.Core;
using Content.Client.CMU14.ZLevels.Culling;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Maps;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Containers;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Profiling;
using Robust.Shared.Prototypes;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    [Dependency] private ITileDefinitionManager _tile = default!;
    [Dependency] private ProfManager _prof = default!;
    [Dependency] private Robust.Shared.Timing.IGameTiming _timing = default!;

    private static readonly ProtoId<ShaderPrototype> StencilClearShader = "StencilClear";
    private static readonly ProtoId<ShaderPrototype> StencilMaskShader = "StencilMask";
    private static readonly ProtoId<ShaderPrototype> StencilEqualDrawShader = "StencilEqualDraw";
    private static readonly Color StairPreviewTint = new(0.05f, 0.05f, 0.05f, 0.48f);

    // Screens are cached for the whole client process while entity systems are rebuilt on every
    // reconnect. Resolve these per use; a cached reference is a dead system after one reconnect.
    private CMUClientZLevelsSystem _zLevels => _entityManager.System<CMUClientZLevelsSystem>();
    private SharedMapSystem _mapSystem => _entityManager.System<SharedMapSystem>();
    private SharedTransformSystem _transform => _entityManager.System<SharedTransformSystem>();
    private EntityLookupSystem _lookup => _entityManager.System<EntityLookupSystem>();
    private ExamineSystem _examine => _entityManager.System<ExamineSystem>();
    private SharedContainerSystem _containers => _entityManager.System<SharedContainerSystem>();
    private CMUZLevelSpriteCullingSystem _spriteCulling => _entityManager.System<CMUZLevelSpriteCullingSystem>();
    private EntityQuery<TransformComponent> _xformQuery => _entityManager.GetEntityQuery<TransformComponent>();
    private ShaderInstance? _stencilClearShaderInstance;
    private ShaderInstance? _stencilMaskShaderInstance;
    private ShaderInstance? _stencilEqualDrawShaderInstance;

    private List<Entity<MapGridComponent>> _zLevelGrids = new();
    private List<Entity<MapGridComponent>> _stairPreviewGrids = new();
    private EntityUid? _stairPreviewFullGrid;
    private readonly List<StairPreviewOrigin> _stairPreviewOrigins = new(CMUZLevelViewerComponent.MaxStairPreviewPositions);
    private readonly CMUZViewportRenderPlan _zRenderPlan = new();
    private readonly CMUZViewportRenderPlan _lightingPlan = new();
    private readonly LowerOpeningQuery?[] _lowerQueries =
        new LowerOpeningQuery?[CMUSharedZLevelsSystem.MaxZLevelsBelowRendering];
    private readonly List<Box2> _stairPreviewTileBounds = new();
    private readonly Vector2[] _stairPreviewStencilCorners = new Vector2[4];
    private readonly List<Box2> _zOpeningBounds = new();
    private readonly List<Box2> _zLowerOpeningBounds = new();
    private readonly ZEye _zEye = new();
    private readonly ZEye _stairPreviewEye = new();
    private IClydeViewport? _stairPreviewViewport;
    private bool _drawStairPreviewComposite;
    // AU14 (building overhaul): "faint upper" rooftop-awareness pass. Reuses the stair-preview offscreen
    // viewport (the two are mutually exclusive: the faint pass only runs when neither LookUp nor
    // StairPreviewUp is active, which is exactly when the stair-preview composite is idle).
    private bool _drawFaintUpperComposite;
    private float _faintUpperAlpha;
    private EntityUid? _lastZLevelEyeEntity;
    private EntityUid? _lastZLevelViewEntity;
    private TimeSpan _zLowerRenderGraceUntil = TimeSpan.Zero;
    private int _zLowerRenderGraceLowestDepth;
    private IEye? _zLowerRenderGraceEye;
    private EntityUid? _zLowerRenderGraceViewer;
    private EntityUid? _zLowerRenderGraceMap;
    private bool _zRenderDiagnostics;

    internal static ZLevelRenderDebugStats LastZRenderDebugStats { get; } = new();

    /// <summary>Allows focused camera feeds to render depth passes without distance blur.</summary>
    public bool ApplyZLevelBlur { get; set; } = true;

    /// <summary>
    /// CAS target and mortar camera feeds blur lower levels by <see cref="CMUZLevelsCVars.OrdnanceCameraBlurStrength"/>
    /// instead of the general z-level blur strength.
    /// </summary>
    public bool UseOrdnanceCameraBlur { get; set; }

    internal float GetZLevelBlurStrength()
        => GetZLevelBlurStrength(_cfg, UseOrdnanceCameraBlur);

    internal static float GetZLevelBlurStrength(IConfigurationManager cfg, bool ordnanceCamera)
        => cfg.GetCVar(ordnanceCamera ? CMUZLevelsCVars.OrdnanceCameraBlurStrength : CMUZLevelsCVars.BlurStrength);

    private bool TryFindEmptyTilesInAabb(
        CMUZLevelOpeningCache.RenderQuery query,
        EntityUid mapUid,
        Box2 worldAabb,
        List<Box2> openingBounds,
        int maxRects)
    {
        if (!_xformQuery.TryComp(mapUid, out var xform))
            return true;

        var foundOpening = query.Find(
            _zLevels.OpeningCache,
            _timing.CurFrame,
            xform.MapID,
            worldAabb,
            openingBounds,
            out _,
            maxRects is 0 or int.MaxValue ? int.MaxValue : maxRects + 1,
            _zLevelGrids,
            _mapSystem,
            _transform,
            _tile);

        return _zLevelGrids.Count == 0 || foundOpening;
    }

    internal void RenderZLevelPasses(IClydeViewport viewport, IRenderHandle handle)
    {
        if (!_entityManager.EntitySysManager.TryGetEntitySystem<CMUClientZLevelsSystem>(out _))
        {
            ClearZLevelCompositeState();
            ResetLowerRenderGrace();
            viewport.Render();
            return;
        }

        using var renderState = new CMUZViewportRenderState(viewport);
        _zEye.ApplyZLevelBlur = ApplyZLevelBlur;
        _zEye.UseOrdnanceCameraBlur = UseOrdnanceCameraBlur;
        viewport.ClearColor = Color.Black;
        ClearZLevelCompositeState();
        _zRenderPlan.Reset(LowerRenderGracePending());
        _zRenderDiagnostics = _cfg.GetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled);
        if (_zRenderDiagnostics)
            LastZRenderDebugStats.Reset(_requestedScale, _curRenderScale);
        var totalStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;

        var zLevelsEnabled = _cfg.GetCVar(CMUZLevelsCVars.Enabled);
        var renderEnabled = _cfg.GetCVar(CMUZLevelsCVars.RenderEnabled);

        if (_eye is null ||
            !ShouldUseZLevelRenderPasses(
                zLevelsEnabled,
                renderEnabled))
        {
            ResetLowerRenderGrace();
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.SkipReason = _eye is null
                    ? "no viewport eye"
                    : !zLevelsEnabled
                        ? "cmu.zlevels.enabled=false"
                        : !renderEnabled
                            ? "cmu.zlevels.render_enabled=false"
                            : "z render disabled";
            var renderStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
            RenderZSpritePass(viewport);
            if (_zRenderDiagnostics)
            {
                LastZRenderDebugStats.BasePassRendered = true;
                LastZRenderDebugStats.BaseRenderMs = GetElapsedMilliseconds(renderStart);
                LastZRenderDebugStats.TotalRenderMs = GetElapsedMilliseconds(totalStart);
            }
            return;
        }

        var fallbackEye = _eye;
        _zEye.SourceEye = fallbackEye;

        using var zRenderProfile = _prof.Group("CMU Z Render");

        var hasViewer = TryGetZLevelViewEntity(fallbackEye, out var viewEntity, out var zLevelViewer, out var viewXform);
        // On a rapid transition the camera and its target can briefly be on different
        // maps. Never composite a reduced copy of the camera map as its own background.
        if (!hasViewer || viewXform.MapUid is null || viewXform.MapID != fallbackEye.Position.MapId)
        {
            ResetLowerRenderGrace();
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.SkipReason = hasViewer ? "camera changing maps" : "no Z-level viewer for current eye";
            var renderStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
            RenderZSpritePass(viewport);
            if (_zRenderDiagnostics)
            {
                LastZRenderDebugStats.BasePassRendered = true;
                LastZRenderDebugStats.BaseRenderMs = GetElapsedMilliseconds(renderStart);
                LastZRenderDebugStats.TotalRenderMs = GetElapsedMilliseconds(totalStart);
            }
            return;
        }

        if (!ReferenceEquals(_zLowerRenderGraceEye, fallbackEye) ||
            _zLowerRenderGraceViewer != viewEntity ||
            _zLowerRenderGraceMap != viewXform.MapUid)
        {
            ResetLowerRenderGrace();
            _zLowerRenderGraceEye = fallbackEye;
            _zLowerRenderGraceViewer = viewEntity;
            _zLowerRenderGraceMap = viewXform.MapUid;
        }

        // Resolve the actual upper pass once. The viewer flag can outlive the upper
        // map during a transition, which must leave the camera's own floor sharp.
        MapComponent? upperMap = null;
        if (zLevelViewer.LookUp || zLevelViewer.StairPreviewUp)
            _zLevels.TryMapOffset(viewXform.MapUid.Value, 1, out _, out upperMap);
        var lookingUp = zLevelViewer.LookUp && upperMap != null;
        var maxDepth = CMUZRenderSettings.Depth(_cfg);
        _secondaryScale = CMUZRenderSettings.Scale(_cfg);
        _crop = _cfg.GetCVar(CMUZRenderSettings.Crop);
        // RuCM CFB-05: preserve the open line of sight through multiple floors.
        var lookUp = lookingUp
            ? _zLevels.GetOpenUpperShotViewDepth(viewXform.MapUid.Value, fallbackEye.Position.Position, Math.Max(1, maxDepth))
            : upperMap == null ? 0 : 1;
        var maxOpeningRects = Math.Max(0, _cfg.GetCVar(CMUZLevelsCVars.MaxOpeningRectsPerPass));
        var lowestDepth = 0;
        var weatherSourceMapId = GetWeatherSourceMapId(viewXform.MapUid.Value, viewXform.MapID);
        if (!TryGetViewportWorldAabb(viewport, out var viewportWorldAabb))
        {
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.SkipReason = "no viewport world bounds";
            var renderStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
            RenderZSpritePass(viewport);
            if (_zRenderDiagnostics)
            {
                LastZRenderDebugStats.BasePassRendered = true;
                LastZRenderDebugStats.BaseRenderMs = GetElapsedMilliseconds(renderStart);
                LastZRenderDebugStats.TotalRenderMs = GetElapsedMilliseconds(totalStart);
            }
            return;
        }

        if (_zRenderDiagnostics)
        {
            LastZRenderDebugStats.UsedZRender = true;
            LastZRenderDebugStats.SkipReason = "rendered";
            LastZRenderDebugStats.BaseMapId = viewXform.MapID;
            LastZRenderDebugStats.MaxDepth = maxDepth;
            LastZRenderDebugStats.LookUpDepth = lookUp;
            LastZRenderDebugStats.ViewerLookUp = zLevelViewer.LookUp;
            LastZRenderDebugStats.StairPreviewUp = zLevelViewer.StairPreviewUp;
            LastZRenderDebugStats.BaseMapUid = viewXform.MapUid;
            LastZRenderDebugStats.ViewportWorldAabb = viewportWorldAabb;
            LastZRenderDebugStats.ViewportWorldArea = GetArea(viewportWorldAabb);
        }
        var zRenderRotation = -fallbackEye.Rotation;
        var zRenderOffsetPerDepth = zRenderRotation.ToWorldVec() * CMUClientZLevelsSystem.ZLevelOffset;
        if (_zRenderDiagnostics)
            LastZRenderDebugStats.ZRenderOffsetPerDepth = zRenderOffsetPerDepth;

        _zOpeningBounds.Clear();
        using (var openingProfile = _prof.Group("CMU Z Opening Query"))
        {
            var openingStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
            var currentOpeningStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
            var hasLowerMap = _zLevels.TryMapOffset(viewXform.MapUid.Value, -1, out _);
            var needOpenings = maxDepth > 0 && hasLowerMap ||
                lookingUp && _cfg.GetCVar(CMUZLevelsCVars.VisibleEntityIndicators);
            var hasOpenings = needOpenings && TryFindEmptyTilesInAabb(
                _zLevels.ViewOpenings,
                viewXform.MapUid.Value,
                viewportWorldAabb,
                _zOpeningBounds,
                maxOpeningRects);
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.CurrentOpeningQueryMs = GetElapsedMilliseconds(currentOpeningStart);

            if (_zRenderDiagnostics)
            {
                LastZRenderDebugStats.OpeningQueryRan = needOpenings;
                LastZRenderDebugStats.OpeningQueryReused = needOpenings && _zLevels.ViewOpenings.Reused;
                LastZRenderDebugStats.OpeningQueryFoundOpening = hasOpenings;
                LastZRenderDebugStats.OpeningsBeforeLos = _zOpeningBounds.Count;
                LastZRenderDebugStats.OpeningBoundsTruncated = maxOpeningRects > 0 && _zOpeningBounds.Count > maxOpeningRects;
                LastZRenderDebugStats.OpeningQueryConservativeNoBounds = hasOpenings && _zOpeningBounds.Count == 0;
                LastZRenderDebugStats.OpeningAreaBeforeLos = GetAreaSum(_zOpeningBounds);
            }

            var completeOpenings = (maxOpeningRects == 0 || _zOpeningBounds.Count <= maxOpeningRects) &&
                !(hasOpenings && _zOpeningBounds.Count == 0);
            _zRenderPlan.BaseOpenings.SetOpenings(
                viewXform.MapID, viewportWorldAabb, _zOpeningBounds, completeOpenings);
            hasOpenings = _zRenderPlan.BaseOpenings.Visibility != CMUZVisibility.Hidden;

            // A finite set of failed point rays cannot prove an entire aperture hidden. Geometry
            // admission therefore needs no LOS sampling; the current map's FOV still masks the result.
            if (_zRenderDiagnostics)
            {
                LastZRenderDebugStats.OpeningsAfterLos = _zOpeningBounds.Count;
                LastZRenderDebugStats.OpeningLosConservativeFallback = hasOpenings;
                LastZRenderDebugStats.OpeningLosMode = hasOpenings ? "geometry; LOS unknown" : "closed geometry";
                LastZRenderDebugStats.OpeningAreaAfterLos = GetAreaSum(_zOpeningBounds);
            }

            if (_zRenderDiagnostics)
                LastZRenderDebugStats.VisibleCurrentOpenings = hasOpenings;
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.HasLowerMap = hasLowerMap;

            var lowerDiscoveryStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
            if (hasOpenings &&
                maxDepth > 0 &&
                hasLowerMap)
            {
                lowestDepth = DiscoverLowerDepth(_zRenderPlan, viewport, viewXform.MapUid.Value,
                    zRenderOffsetPerDepth, lookingUp, maxDepth, maxOpeningRects,
                    _secondaryScale, _zRenderDiagnostics);
            }
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.LowerDepthDiscoveryMs = GetElapsedMilliseconds(lowerDiscoveryStart);

            // A complete empty tile window proves there is no contribution. Grace is
            // useful for sub-pixel edge crossings, never for a floor that just closed.
            if (completeOpenings && _zOpeningBounds.Count == 0)
                _zLowerRenderGraceLowestDepth = 0;
            ApplyLowerRenderGrace(maxDepth, hasLowerMap, ref lowestDepth);

            if (_zRenderDiagnostics)
            {
                LastZRenderDebugStats.LowerSuppressedByOpeningGate = maxDepth > 0 &&
                    hasLowerMap &&
                    lowestDepth == 0 &&
                    !hasOpenings;
                LastZRenderDebugStats.OpeningQueryTotalMs = GetElapsedMilliseconds(openingStart);
            }
        }

        if (_zRenderDiagnostics)
            LastZRenderDebugStats.LowestDepth = lowestDepth;

        // Level drawn last onto the viewport; a stair preview is composited separately.
        var finalDepth = lookingUp ? lookUp : 0;

        // Blind viewers must not see the level above through the separate composites.
        var viewerBlind = _entityManager.TryGetComponent(viewEntity, out BlindableComponent? blindable) && blindable.IsBlind;
        using (var passProfile = _prof.Group("CMU Z Render Passes"))
        {
            var drewLower = lowestDepth < 0 && RenderLowerViews(handle, viewport, fallbackEye,
                viewXform.MapUid.Value, viewXform.MapID, weatherSourceMapId, lowestDepth, lookUp);
            if (!drewLower)
                InvalidateLowerFrames();
            for (var depth = 0; depth <= lookUp; depth++)
            {
                _zEye.CroppedBounds = null;
                var target = viewport;
                if (depth == 0)
                {

                    // The base pass must describe the passes actually rendered too.
                    // Inferring them from the existence of a lower map suppressed
                    // parallax when the opening gate skipped that lower level.
                    _zEye.LowestDepth = lowestDepth;
                    _zEye.Depth = 0;
                    _zEye.HighestDepth = lookUp;
                    _zEye.BaseMapId = viewXform.MapID;
                    _zEye.WeatherSourceMapId = viewXform.MapID;
                    _zEye.Position = fallbackEye.Position;
                    _zEye.DrawFov = fallbackEye.DrawFov;
                    _zEye.DrawLight = fallbackEye.DrawLight;
                    _zEye.Offset = fallbackEye.Offset;
                    _zEye.Rotation = fallbackEye.Rotation;
                    _zEye.Scale = fallbackEye.Scale;
                    _zEye.VisualZOffset = Vector2.Zero;
                    _zEye.BlurCurrentLevel = lookingUp;
                    _zEye.IsFinalPass = finalDepth == 0;
                    _zEye.ConfigureVisibleEntityIndicators(false, _zOpeningBounds);
                    target.Eye = _zEye;
                }
                else
                {
                    if (depth > 1)
                        _zLevels.TryMapOffset(viewXform.MapUid.Value, depth, out _, out upperMap);
                    if (upperMap == null)
                        continue;

                    Angle rotation = fallbackEye.Rotation * -1;
                    var offset = rotation.ToWorldVec() * CMUClientZLevelsSystem.ZLevelOffset * depth;
                    var renderPosition = fallbackEye.Position.Position;
                    var fovPosition = renderPosition;
                    var eyeOffset = fallbackEye.Offset + offset;
                    var separateStairPreview = depth == 1 &&
                        zLevelViewer.StairPreviewUp &&
                        !zLevelViewer.LookUp;

                    if (separateStairPreview)
                    {
                        SetStairPreviewOrigins(zLevelViewer, _transform.GetWorldPosition(viewXform));
                        if (_stairPreviewOrigins.Count == 0)
                            continue;

                        fovPosition = _stairPreviewOrigins[0].Position;
                        eyeOffset += renderPosition - fovPosition;
                    }

                    _zEye.LowestDepth = lowestDepth;
                    _zEye.Depth = depth;
                    _zEye.HighestDepth = lookUp;
                    _zEye.BaseMapId = viewXform.MapID;
                    _zEye.WeatherSourceMapId = weatherSourceMapId;
                    _zEye.Position = new MapCoordinates(fovPosition, upperMap.MapId);
                    _zEye.DrawFov = fallbackEye.DrawFov && depth >= 0;
                    _zEye.DrawLight = fallbackEye.DrawLight;
                    _zEye.Offset = eyeOffset;
                    _zEye.Rotation = fallbackEye.Rotation;
                    _zEye.Scale = fallbackEye.Scale;
                    _zEye.VisualZOffset = offset;
                    _zEye.BlurCurrentLevel = false;
                    _zEye.IsFinalPass = depth == finalDepth;
                    _zEye.ConfigureVisibleEntityIndicators(
                        _cfg.GetCVar(CMUZLevelsCVars.VisibleEntityIndicators) && depth == 1 && !separateStairPreview,
                        _zOpeningBounds);

                    if (separateStairPreview)
                    {
                        if (viewerBlind)
                            continue;

                        var stairPreviewStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
                        if (RenderStairPreviewComposite(viewport, _zEye) && _zRenderDiagnostics)
                            LastZRenderDebugStats.StairPreviewCompositesRendered++;
                        if (_zRenderDiagnostics)
                            LastZRenderDebugStats.StairPreviewRenderMs += GetElapsedMilliseconds(stairPreviewStart);
                        continue;
                    }

                    target.Eye = _zEye;
                }

                target.ClearColor = !drewLower && depth == 0 ? Color.Black : null;
                var renderStart = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
                RenderZSpritePass(target);
                if (_zRenderDiagnostics)
                {
                    var renderMs = GetElapsedMilliseconds(renderStart);
                    if (depth > 0)
                    {
                        LastZRenderDebugStats.UpperPassesRendered++;
                        LastZRenderDebugStats.UpperRenderMs += renderMs;
                    }
                    else
                    {
                        LastZRenderDebugStats.BasePassRendered = true;
                        LastZRenderDebugStats.BaseRenderMs += renderMs;
                    }
                }
            }
        }

        // AU14 (building overhaul): stage 1 of the look-up cycle. When the viewer toggled faint mode, is not
        // already looking up and is not under a ceiling, ghost the level directly above at low alpha.
        if (lookUp == 0 && zLevelViewer.FaintUp && !viewerBlind)
            RenderFaintUpperComposite(viewport, fallbackEye, viewXform, lowestDepth, weatherSourceMapId);

        if (_zRenderDiagnostics)
            LastZRenderDebugStats.TotalRenderMs = GetElapsedMilliseconds(totalStart);
    }

    private void RenderZSpritePass(IClydeViewport viewport, CMUZVisibilityMask? mask = null)
    {
        if (!_entityManager.EntitySysManager.TryGetEntitySystem<CMUClientZLevelsSystem>(out _))
        {
            viewport.Render();
            return;
        }

        _zLevels.RenderViewport(viewport, mask);
        if (mask is null || !_zRenderDiagnostics)
            return;

        LastZRenderDebugStats.SpriteCullCandidates += _spriteCulling.LastCandidates;
        LastZRenderDebugStats.SpritesCulled += _spriteCulling.LastHidden;
        if (_spriteCulling.LastAdaptiveSkip)
            LastZRenderDebugStats.AdaptiveCullSkips++;
    }

    // Grace renders the lower passes against the previous frame's aperture masks. Without them
    // FindLowerPass misses on MapId and the whole level below renders unmasked for the window.
    private bool LowerRenderGracePending()
        => _zLowerRenderGraceLowestDepth < 0
            && _timing.CurTime <= _zLowerRenderGraceUntil;

    private void ResetLowerRenderGrace()
    {
        _zLowerRenderGraceUntil = TimeSpan.Zero;
        _zLowerRenderGraceLowestDepth = 0;
        InvalidateLowerFrames();
        _zRenderPlan.Reset();
        _zLowerRenderGraceEye = null;
        _zLowerRenderGraceViewer = null;
        _zLowerRenderGraceMap = null;
    }

    internal static bool ShouldUseZLevelRenderPasses(bool zLevelsEnabled, bool renderEnabled)
    {
        return zLevelsEnabled &&
               renderEnabled;
    }

    private void ApplyLowerRenderGrace(int maxDepth, bool hasLowerMap, ref int lowestDepth)
    {
        var graceSeconds = Math.Max(0f, _cfg.GetCVar(CMUZLevelsCVars.LowerRenderVisibilityGrace));
        if (_zRenderDiagnostics)
            LastZRenderDebugStats.LowerRenderGraceSeconds = graceSeconds;

        if (lowestDepth < 0)
        {
            _zLowerRenderGraceLowestDepth = lowestDepth;
            _zLowerRenderGraceUntil = graceSeconds > 0f
                ? _timing.CurTime + TimeSpan.FromSeconds(graceSeconds)
                : TimeSpan.Zero;

            if (_zRenderDiagnostics)
            {
                LastZRenderDebugStats.LowerRenderGraceLowestDepth = _zLowerRenderGraceLowestDepth;
                LastZRenderDebugStats.LowerRenderGraceRemainingMs = graceSeconds * 1000d;
            }
            return;
        }

        if (graceSeconds > 0f &&
            maxDepth > 0 &&
            hasLowerMap &&
            _zLowerRenderGraceLowestDepth < 0 &&
            _timing.CurTime <= _zLowerRenderGraceUntil)
        {
            lowestDepth = Math.Clamp(_zLowerRenderGraceLowestDepth, -maxDepth, -1);
            if (_zRenderDiagnostics)
            {
                LastZRenderDebugStats.LowerRenderGraceActive = true;
                LastZRenderDebugStats.LowerRenderGraceLowestDepth = lowestDepth;
                LastZRenderDebugStats.LowerRenderGraceRemainingMs = Math.Max(
                    0d,
                    (_zLowerRenderGraceUntil - _timing.CurTime).TotalMilliseconds);
            }
            return;
        }

        _zLowerRenderGraceLowestDepth = 0;
        _zLowerRenderGraceUntil = TimeSpan.Zero;
    }

    // Lighting runs before drawing. Compute the same conservative chain for the actual
    // main eye, never for a remote camera or the viewport that last wrote diagnostics.
    internal bool TryGetLightingDepths(EntityUid player, EntityUid map, MapId mapId, Box2 bounds,
        IReadOnlyList<Box2> openings, int maxDepth, int limit, List<int> admitted)
    {
        admitted.Clear();
        if (!RenderZLevels || _eye == null || _viewport == null || _eye.Position.MapId != mapId ||
            !ReferenceEquals(_viewport.Eye, _eye) ||
            !TryGetZLevelViewEntity(_eye, out var entity, out var viewer, out var transform) ||
            entity != player || transform.MapUid != map)
            return false;

        _lightingPlan.Reset();
        _lightingPlan.BaseOpenings.SetOpenings(mapId, bounds, openings, true);
        if (_lightingPlan.BaseOpenings.Visibility == CMUZVisibility.Hidden)
            return !LowerRenderGracePending() || openings.Count == 0;

        var shift = (-_eye.Rotation).ToWorldVec() * CMUClientZLevelsSystem.ZLevelOffset;
        DiscoverLowerDepth(_lightingPlan, _viewport, map, shift, viewer.LookUp, maxDepth, limit,
            CMUZRenderSettings.Scale(_cfg), false, admitted);
        return true;
    }

    private int DiscoverLowerDepth(CMUZViewportRenderPlan plan, IClydeViewport viewport, EntityUid map,
        Vector2 zRenderOffsetPerDepth, bool lookUp, int maxDepth, int maxOpeningRects, float scale,
        bool diagnostics, List<int>? admitted = null)
    {
        var lowestDepth = 0;
        plan.LowerChain.SetProjected(plan.BaseOpenings, plan.BaseOpenings.MapId, Vector2.Zero);

        var chainDepth = 0;
        var chainMap = map;
        var filterMargin = GetLowerFilterMargin(viewport, scale);
        for (var i = -1; i >= -maxDepth; i--)
        {
            if (diagnostics)
                LastZRenderDebugStats.LowerDepthsChecked++;
            if (!_zLevels.TryMapOffset(map, i, out var mapUidBelow, out var lowerMapComp))
                continue;

            // Only search the previous floor for openings once a deeper map actually exists.
            // A high depth limit should cost no tile queries below the last mapped floor.
            if (chainDepth != 0)
            {
                var start = diagnostics ? Stopwatch.GetTimestamp() : 0;
                var open = FindLowerChainOpenings(plan, chainDepth, chainMap, plan.LowerPass(chainDepth), maxOpeningRects);
                if (diagnostics)
                    LastZRenderDebugStats.LowerDepthOpeningQueryMs += GetElapsedMilliseconds(start);
                if (!open)
                {
                    if (diagnostics)
                        LastZRenderDebugStats.LowerDepthBreakDepth = chainDepth;
                    break;
                }
            }

            var pass = plan.LowerPass(i);
            pass.SetProjected(plan.LowerChain, lowerMapComp.MapId,
                zRenderOffsetPerDepth * (i - chainDepth),
                filterMargin * (chainDepth == 0 && lookUp ? 2f : 1f));
            chainDepth = i;
            chainMap = mapUidBelow.Value.Owner;
            if (pass.Visibility == CMUZVisibility.Hidden)
            {
                if (diagnostics)
                    LastZRenderDebugStats.LowerDepthBreakDepth = i;
                break;
            }

            lowestDepth = i;
            plan.SetLowerMap(i, chainMap, lowerMapComp.MapId);
            admitted?.Add(i);
            if (diagnostics)
                LastZRenderDebugStats.LowerDepthsWithMaps++;
        }

        return lowestDepth;
    }

    private bool FindLowerChainOpenings(CMUZViewportRenderPlan plan, int depth, EntityUid mapUid,
        CMUZVisibilityMask pass, int maxOpeningRects)
    {
        _zLowerOpeningBounds.Clear();

        // Query once for the floor. The AABB is broad phase only; intersections below retain each
        // aperture separately, so an L-shaped shaft never becomes its filled rectangular union.
        var searchBounds = pass.Bounds[0];
        for (var i = 1; i < pass.Bounds.Count; i++)
            searchBounds = searchBounds.Union(pass.Bounds[i]);

        var query = _lowerQueries[-depth - 1] ??= new LowerOpeningQuery();
        var found = TryFindEmptyTilesInAabb(
            query.Tiles,
            mapUid,
            searchBounds,
            _zLowerOpeningBounds,
            maxOpeningRects);
        var complete = !(found && _zLowerOpeningBounds.Count == 0) &&
            (maxOpeningRects == 0 || _zLowerOpeningBounds.Count <= maxOpeningRects);
        query.Clip(plan.LowerChain, pass, _zLowerOpeningBounds, complete, maxOpeningRects);
        return plan.LowerChain.Visibility != CMUZVisibility.Hidden;
    }

    // Lighting and drawing often intersect the same two fragmented sets of openings.
    // Reuse only the exact intersection. RenderQuery validates the tile window and
    // grid transforms, and the other input is the incoming pass in world coordinates.
    private sealed class LowerOpeningQuery
    {
        public readonly CMUZLevelOpeningCache.RenderQuery Tiles = new();
        private readonly List<Box2> _incoming = new();
        private readonly List<Box2> _clipped = new();

        public void Clip(CMUZVisibilityMask chain, CMUZVisibilityMask pass, List<Box2> openings,
            bool complete, int limit)
        {
            var cache = complete && (long) pass.Bounds.Count * openings.Count >= 256;
            if (cache && Tiles.Reused && Matches(pass.Bounds))
            {
                chain.SetOpenings(pass.MapId, pass.WorldBounds, _clipped, true);
                return;
            }

            _incoming.Clear();
            _clipped.Clear();
            chain.SetProjected(pass, pass.MapId, Vector2.Zero);
            if (chain.IntersectOpenings(openings, complete, limit) && cache)
            {
                _incoming.AddRange(pass.Bounds);
                _clipped.AddRange(chain.Bounds);
            }
        }

        private bool Matches(IReadOnlyList<Box2> bounds)
        {
            if (_incoming.Count != bounds.Count)
                return false;
            for (var i = 0; i < bounds.Count; i++)
            {
                if (!_incoming[i].Equals(bounds[i]))
                    return false;
            }

            return true;
        }
    }

    private float GetLowerFilterMargin(IClydeViewport viewport, float scale)
    {
        // zblur samples at most two screen pixels away. Keep their source pixels around every
        // aperture, plus one for texture filtering; repeated lower passes accumulate this support.
        var pixels = 1f;
        if (_cfg.GetCVar(CMUZLevelsCVars.BlurEnabled))
            pixels += Math.Clamp(GetZLevelBlurStrength(), 0f, 2f);

        viewport.Eye!.GetViewMatrixInv(out var inverse, viewport.RenderScale);
        var xStep = Vector2.TransformNormal(Vector2.UnitX / EyeManager.PixelsPerMeter, inverse);
        var yStep = Vector2.TransformNormal(Vector2.UnitY / EyeManager.PixelsPerMeter, inverse);
        return (xStep.Length() + yStep.Length()) * pixels / scale;
    }

    private static double GetElapsedMilliseconds(long start)
    {
        return (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
    }

    private static float GetArea(Box2 bounds)
    {
        return Math.Max(0f, bounds.Width) * Math.Max(0f, bounds.Height);
    }

    private static float GetAreaSum(List<Box2> bounds)
    {
        var area = 0f;
        foreach (var bound in bounds)
        {
            area += GetArea(bound);
        }

        return area;
    }

    private bool TryGetZLevelViewEntity(
        IEye fallbackEye,
        out EntityUid viewEntity,
        out CMUZLevelViewerComponent viewer,
        out TransformComponent xform)
    {
        viewEntity = default;
        viewer = default!;
        xform = default!;

        if (TryGetCachedZLevelViewEntity(fallbackEye, out viewEntity, out viewer, out xform))
            return true;

        var query = _entityManager.EntityQueryEnumerator<EyeComponent>();
        while (query.MoveNext(out var uid, out var eye))
        {
            if (!ReferenceEquals(eye.Eye, fallbackEye))
                continue;

            var candidate = eye.Target ?? uid;
            if (TryResolveZLevelViewer(candidate, out viewEntity, out viewer, out xform))
            {
                CacheZLevelViewEntity(uid, viewEntity);
                return true;
            }

            // Remote eyes without a Z-level viewer use the normal camera renderer.
            // Falling back to the owner would render the owner's map at the remote coordinates.
            ClearZLevelViewEntityCache();
            return false;
        }

        ClearZLevelViewEntityCache();
        return false;
    }

    private bool TryGetCachedZLevelViewEntity(
        IEye fallbackEye,
        out EntityUid viewEntity,
        out CMUZLevelViewerComponent viewer,
        out TransformComponent xform)
    {
        viewEntity = default;
        viewer = default!;
        xform = default!;

        if (_lastZLevelEyeEntity is not { } eyeEntity ||
            _lastZLevelViewEntity is null ||
            !_entityManager.TryGetComponent<EyeComponent>(eyeEntity, out var eye) ||
            !ReferenceEquals(eye.Eye, fallbackEye))
        {
            return false;
        }

        var candidate = eye.Target ?? eyeEntity;
        if (TryResolveZLevelViewer(candidate, out viewEntity, out viewer, out xform))
        {
            CacheZLevelViewEntity(eyeEntity, viewEntity);
            return true;
        }

        ClearZLevelViewEntityCache();
        return false;
    }

    private void CacheZLevelViewEntity(EntityUid eyeEntity, EntityUid viewEntity)
    {
        _lastZLevelEyeEntity = eyeEntity;
        _lastZLevelViewEntity = viewEntity;
    }

    private void ClearZLevelViewEntityCache()
    {
        _lastZLevelEyeEntity = null;
        _lastZLevelViewEntity = null;
    }

    private bool TryResolveZLevelViewer(
        EntityUid candidate,
        out EntityUid viewEntity,
        out CMUZLevelViewerComponent viewer,
        out TransformComponent xform)
    {
        viewEntity = default;
        viewer = default!;
        xform = default!;

        var current = candidate;
        for (var i = 0; i < 8; i++)
        {
            if (_entityManager.TryGetComponent<CMUZLevelViewerComponent>(current, out var currentViewer) &&
                _xformQuery.TryComp(current, out var currentXform) &&
                currentXform.MapUid is not null)
            {
                viewEntity = current;
                viewer = currentViewer;
                xform = currentXform;
                return true;
            }

            if (!_containers.TryGetContainingContainer((current, null, null), out var container))
            {
                break;
            }

            current = container.Owner;
        }

        return false;
    }

    private MapId GetWeatherSourceMapId(EntityUid baseMap, MapId fallback)
    {
        if (!_zLevels.TryGetZNetwork(baseMap, out var network) ||
            !_zLevels.TryGetMapAtDepth(network.Value, 0, out _, out var groundMapComp))
        {
            return fallback;
        }

        return groundMapComp.MapId;
    }

    private bool RenderStairPreviewComposite(IClydeViewport sourceViewport, ZEye sourceEye)
    {
        CopyZEye(_stairPreviewEye, sourceEye);
        _stairPreviewEye.DrawFov = false;
        _stairPreviewEye.ConfigureVisibleEntityIndicators(false, _zOpeningBounds);

        using var state = new CMUZViewportRenderState(sourceViewport);
        sourceViewport.Eye = _stairPreviewEye;
        if (!BuildStairPreviewMask(sourceViewport))
            return false;

        _previewRegion = _crop
            ? CMUZRenderRegion.Fit(sourceViewport.Size, _secondaryScale, sourceViewport.GetWorldToLocalMatrix(),
                _stairPreviewTileBounds, 32, _previewRegion.Extent)
            : CMUZRenderRegion.Full(sourceViewport.Size, _secondaryScale);
        var target = PreparePreviewTarget(sourceViewport, _stairPreviewEye);
        _stairPreviewEye.Offset += _previewRegion.CameraShift(_stairPreviewEye,
            sourceViewport.RenderScale, sourceViewport.Size);
        if (_previewRegion.Extent != sourceViewport.Size && TryGetViewportWorldAabb(target, out var crop))
            _stairPreviewEye.CroppedBounds = crop;
        RenderZSpritePass(target, _zRenderPlan.StairPreview);

        _drawStairPreviewComposite = true;
        return true;
    }

    private IClydeViewport PreparePreviewTarget(IClydeViewport source, ZEye eye)
    {
        var target = PrepareTarget(source, ref _stairPreviewViewport, _previewRegion, "cmu-z-stair-preview");
        target.Eye = eye;
        target.ClearColor = Color.Transparent;
        if (_zRenderDiagnostics)
        {
            LastZRenderDebugStats.SecondaryPixels += _previewRegion.Pixels;
            LastZRenderDebugStats.FullSizePixels += (long) source.Size.X * source.Size.Y;
        }

        return target;
    }

    private static void CopyZEye(ZEye target, ZEye source)
    {
        target.SourceEye = source.SourceEye;
        target.CroppedBounds = null;
        target.LowestDepth = source.LowestDepth;
        target.Depth = source.Depth;
        target.HighestDepth = source.HighestDepth;
        target.BaseMapId = source.BaseMapId;
        target.WeatherSourceMapId = source.WeatherSourceMapId;
        target.Position = source.Position;
        target.DrawFov = source.DrawFov;
        target.DrawLight = source.DrawLight;
        target.Offset = source.Offset;
        target.Rotation = source.Rotation;
        target.Scale = source.Scale;
        target.VisualZOffset = source.VisualZOffset;
        target.BlurCurrentLevel = source.BlurCurrentLevel;
        target.IsFinalPass = source.IsFinalPass;
        target.ApplyZLevelBlur = source.ApplyZLevelBlur;
        target.UseOrdnanceCameraBlur = source.UseOrdnanceCameraBlur;
    }

    private void DrawZLevelComposites(IRenderHandle handle, UIBox2i drawBox)
    {
        if (_drawStairPreviewComposite)
            DrawStairPreviewComposite(handle.DrawingHandleScreen, drawBox);

        // AU14 (building overhaul): the faint upper-level ghost is just the offscreen upper pass drawn at
        // low alpha over the frame - no stencil/LOS masking, that's the point (see everything above you).
        if (_drawFaintUpperComposite && _stairPreviewViewport is not null)
        {
            handle.DrawingHandleScreen.DrawTextureRect(
                _stairPreviewViewport.RenderTarget.Texture,
                drawBox,
                Color.White.WithAlpha(_faintUpperAlpha));
        }
    }

    // AU14 (building overhaul): render the level directly above into the offscreen viewport so it can be
    // composited faintly. Skipped when the viewer is under a ceiling (a non-empty tile straight above them):
    // there the roof legitimately hides the upper level, and ghosting it through a roof would be wall-hacks.
    private void RenderFaintUpperComposite(
        IClydeViewport viewport,
        IEye fallbackEye,
        TransformComponent viewXform,
        int lowestDepth,
        MapId weatherSourceMapId)
    {
        if (!_cfg.GetCVar(CMUZLevelsCVars.FaintUpperEnabled))
            return;

        if (viewXform.MapUid is not { } mapUid)
            return;

        if (!_zLevels.TryMapOffset(mapUid, 1, out _, out var upperMapComp))
            return;

        // Ceiling check: a solid tile or roof on the upper map straight above the viewer means we're indoors.
        // Grates can be seen up through.
        var viewerPos = _transform.GetWorldPosition(viewXform);
        var aboveCoords = new MapCoordinates(viewerPos, upperMapComp.MapId);
        if (_mapSystem.TryFindGridAt(aboveCoords, out var upperGridUid, out var upperGridComp))
        {
            var tileRef = _mapSystem.GetTileRef(upperGridUid, upperGridComp, aboveCoords);
            if (!CMUZLevelOpeningCache.CanLookUpThrough(tileRef.Tile, _tile))
                return;
        }

        Angle rotation = fallbackEye.Rotation * -1;
        var offset = rotation.ToWorldVec() * CMUClientZLevelsSystem.ZLevelOffset;

        _zEye.LowestDepth = lowestDepth;
        _zEye.Depth = 1;
        _zEye.HighestDepth = 1;
        _zEye.BaseMapId = viewXform.MapID;
        _zEye.WeatherSourceMapId = weatherSourceMapId;
        _zEye.Position = new MapCoordinates(fallbackEye.Position.Position, upperMapComp.MapId);
        // Keep FOV on (matches the real look-up upper pass): without it the ghost leaked through walls
        // and the viewer's own field-of-view cone, which is a wall-hack.
        _zEye.DrawFov = fallbackEye.DrawFov;
        _zEye.DrawLight = fallbackEye.DrawLight;
        _zEye.Offset = fallbackEye.Offset + offset;
        _zEye.Rotation = fallbackEye.Rotation;
        _zEye.Scale = fallbackEye.Scale;
        _zEye.VisualZOffset = offset;
        _zEye.BlurCurrentLevel = false;
        _zEye.IsFinalPass = false;
        _zEye.ConfigureVisibleEntityIndicators(false, _zOpeningBounds);

        _previewRegion = CMUZRenderRegion.Full(viewport.Size, _secondaryScale);
        RenderZSpritePass(PreparePreviewTarget(viewport, _zEye));

        _faintUpperAlpha = Math.Clamp(_cfg.GetCVar(CMUZLevelsCVars.FaintUpperAlpha), 0.05f, 0.80f);
        _drawFaintUpperComposite = true;
    }

    private void DrawStairPreviewComposite(DrawingHandleScreen screen, UIBox2 drawBox)
    {
        if (_stairPreviewViewport is null ||
            _stairPreviewViewport.Eye is null ||
            _stairPreviewEye.Position.MapId == MapId.Nullspace)
        {
            return;
        }

        var destination = _previewRegion.Destination(drawBox, _viewport!.Size);
        screen.UseShader(GetStencilClearShader());
        screen.DrawRect(drawBox, Color.White);

        screen.UseShader(GetStencilMaskShader());
        DrawStairPreviewFovMask(screen, destination);

        screen.UseShader(GetStencilEqualDrawShader());
        screen.DrawTextureRect(_stairPreviewViewport.RenderTarget.Texture, destination);
        screen.DrawRect(drawBox, StairPreviewTint);

        screen.UseShader(GetStencilClearShader());
        screen.DrawRect(drawBox, Color.White);
        screen.UseShader(null);
    }

    private ShaderInstance GetStencilClearShader()
    {
        return _stencilClearShaderInstance ??= _prototypeManager.Index(StencilClearShader).Instance();
    }

    private ShaderInstance GetStencilMaskShader()
    {
        return _stencilMaskShaderInstance ??= _prototypeManager.Index(StencilMaskShader).Instance();
    }

    private ShaderInstance GetStencilEqualDrawShader()
    {
        return _stencilEqualDrawShaderInstance ??= _prototypeManager.Index(StencilEqualDrawShader).Instance();
    }

    private bool BuildStairPreviewMask(IClydeViewport source)
    {
        _zRenderPlan.StairTiles.Clear();
        _stairPreviewTileBounds.Clear();
        if (_stairPreviewOrigins.Count == 0 ||
            !TryGetViewportWorldAabb(source, out var worldAabb))
        {
            return false;
        }

        var mapId = _stairPreviewEye.Position.MapId;
        Box2? forwardBounds = null;
        foreach (var origin in _stairPreviewOrigins)
        {
            if (CMUZLevelStairPreviewVisibility.TrySearchBounds(origin.ViewerPosition, origin.Position,
                    _stairPreviewEye.VisualZOffset, worldAabb, out var front))
                forwardBounds = forwardBounds?.Union(front) ?? front;
        }

        if (forwardBounds == null && _stairPreviewFullGrid == null)
            return false;

        _stairPreviewGrids.Clear();
        var query = _stairPreviewFullGrid == null ? forwardBounds!.Value : worldAabb;
        _mapSystem.FindGridsIntersecting(mapId, query, ref _stairPreviewGrids, approx: true, includeMap: true);
        foreach (var grid in _stairPreviewGrids)
        {
            var fullGrid = grid.Owner == _stairPreviewFullGrid;
            if (!fullGrid && forwardBounds == null)
                continue;

            var gridMatrix = _transform.GetWorldMatrix(grid.Owner);
            var tileBounds = fullGrid ? worldAabb : forwardBounds!.Value;
            foreach (var tile in _mapSystem.GetTilesIntersecting(grid.Owner, grid.Comp, tileBounds, ignoreEmpty: true))
            {
                if (_zRenderDiagnostics)
                    LastZRenderDebugStats.StairPreviewTilesExamined++;
                var localBounds = _lookup.GetLocalBounds(tile, grid.Comp.TileSize).Enlarged(0.01f);
                var visibleTile = new CMUZViewportRenderPlan.StairTile(
                    Vector2.Transform(localBounds.BottomLeft, gridMatrix),
                    Vector2.Transform(localBounds.TopLeft, gridMatrix),
                    Vector2.Transform(localBounds.TopRight, gridMatrix),
                    Vector2.Transform(localBounds.BottomRight, gridMatrix));
                var bounds = visibleTile.Bounds;
                if (!fullGrid &&
                    !CanAnyStairPreviewOriginSeeTile(visibleTile, mapId, _stairPreviewEye.VisualZOffset))
                    continue;

                _zRenderPlan.StairTiles.Add(visibleTile);
                _stairPreviewTileBounds.Add(bounds);
            }
        }

        _stairPreviewGrids.Clear();
        _zRenderPlan.StairPreview.SetOpenings(mapId, worldAabb, _stairPreviewTileBounds, complete: true, dynamicOnly: false);
        _zRenderPlan.StairPreview.ConfirmVisible();
        if (_zRenderDiagnostics)
            LastZRenderDebugStats.StairPreviewTilesVisible = _zRenderPlan.StairTiles.Count;
        return _zRenderPlan.StairPreview.Visibility != CMUZVisibility.Hidden;
    }

    private void DrawStairPreviewFovMask(DrawingHandleScreen screen, UIBox2 drawBox)
    {
        var corners = _stairPreviewStencilCorners;
        foreach (var tile in _zRenderPlan.StairTiles)
        {
            corners[0] = CompositeWorldToScreen(tile.BottomLeft, drawBox);
            corners[1] = CompositeWorldToScreen(tile.TopLeft, drawBox);
            corners[2] = CompositeWorldToScreen(tile.TopRight, drawBox);
            corners[3] = CompositeWorldToScreen(tile.BottomRight, drawBox);
            screen.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, corners, Color.White);
        }
    }

    private void SetStairPreviewOrigins(CMUZLevelViewerComponent viewer, Vector2 viewerPosition)
    {
        _stairPreviewOrigins.Clear();
        _stairPreviewFullGrid = viewer.StairPreviewGrid;

        var count = Math.Clamp(
            viewer.StairPreviewPositionCount,
            0,
            CMUZLevelViewerComponent.MaxStairPreviewPositions);

        for (var i = 0; i < count; i++)
        {
            var position = i switch
            {
                0 => viewer.StairPreviewPosition,
                1 => viewer.StairPreviewPosition2,
                2 => viewer.StairPreviewPosition3,
                3 => viewer.StairPreviewPosition4,
                _ => default,
            };

            _stairPreviewOrigins.Add(new StairPreviewOrigin(position, viewerPosition));
        }
    }

    private bool CanAnyStairPreviewOriginSeeTile(
        CMUZViewportRenderPlan.StairTile tile,
        MapId mapId,
        Vector2 renderOffset)
    {
        var target = new MapCoordinates(tile.Bounds.Center, mapId);
        foreach (var origin in _stairPreviewOrigins)
        {
            if (!CMUZLevelStairPreviewVisibility.IsInFrontOfStair(
                    origin.ViewerPosition,
                    origin.Position,
                    target.Position - renderOffset))
            {
                continue;
            }

            if (!CMUZLevelStairPreviewVisibility.ProjectedCornersStayInFrontOfStair(
                    origin.ViewerPosition,
                    origin.Position,
                    tile.BottomLeft,
                    tile.TopLeft,
                    tile.TopRight,
                    tile.BottomRight,
                    renderOffset))
            {
                continue;
            }

            var originCoordinates = new MapCoordinates(origin.Position, mapId);
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.StairPreviewLosChecks++;
            if (_examine.InRangeUnOccluded(originCoordinates, target, 0f, null))
                return true;
        }

        return false;
    }

    // Lighting runs before Draw. Sample the same internal pixel rectangle, excluding letterbox bars.
    internal bool TryGetRenderWorldBounds(out Box2 bounds)
    {
        bounds = default;
        if (_eye == null)
            return false;

        EnsureViewportCreated();
        return TryGetViewportWorldAabb(_viewport!, out bounds);
    }

    private static bool TryGetViewportWorldAabb(IClydeViewport viewport, out Box2 worldAabb)
    {
        worldAabb = default;

        if (viewport.Eye is null)
            return false;

        // Use the stock inverse once for all four corners (also works for headless targets).
        viewport.Eye.GetViewMatrixInv(out var inverse, viewport.RenderScale);
        var half = viewport.Size / 2f / EyeManager.PixelsPerMeter;
        var c0 = Vector2.Transform(new Vector2(-half.X, half.Y), inverse);
        var c1 = Vector2.Transform(half, inverse);
        var c2 = Vector2.Transform(-half, inverse);
        var c3 = Vector2.Transform(new Vector2(half.X, -half.Y), inverse);

        var minX = MathF.Min(MathF.Min(c0.X, c1.X), MathF.Min(c2.X, c3.X));
        var minY = MathF.Min(MathF.Min(c0.Y, c1.Y), MathF.Min(c2.Y, c3.Y));
        var maxX = MathF.Max(MathF.Max(c0.X, c1.X), MathF.Max(c2.X, c3.X));
        var maxY = MathF.Max(MathF.Max(c0.Y, c1.Y), MathF.Max(c2.Y, c3.Y));

        worldAabb = new Box2(minX, minY, maxX, maxY);
        return true;
    }

    private Vector2 CompositeWorldToScreen(Vector2 worldPosition, UIBox2 drawBox)
    {
        if (_stairPreviewViewport is null)
            return drawBox.TopLeft;

        var viewportPosition = _stairPreviewViewport.WorldToLocal(worldPosition);
        return drawBox.TopLeft + viewportPosition * (drawBox.Size / (Vector2) _stairPreviewViewport.Size);
    }

    private void ClearZLevelCompositeState()
    {
        _zEye.BaseMapId = MapId.Nullspace;
        _drawStairPreviewComposite = false;
        _drawFaintUpperComposite = false; // AU14: faint upper ghost is re-decided every frame
    }

    internal void NoteZRenderBypassed(string reason)
    {
        _zRenderDiagnostics = _cfg.GetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled);
        if (_zRenderDiagnostics)
        {
            LastZRenderDebugStats.Reset(_requestedScale, _curRenderScale);
            LastZRenderDebugStats.SkipReason = reason;
            LastZRenderDebugStats.BasePassRendered = true;
        }
    }

    private void DisposeZLevelViewports()
    {
        foreach (var slice in _lowerSlices)
            slice.Dispose();
        _previewRegion = default;
        _stairPreviewViewport?.Dispose();
        _stairPreviewViewport = null;
        _lightingPlan.Reset();
        Array.Clear(_lowerQueries);
        // Grace must die with the masks it renders through, else the window renders unmasked.
        ResetLowerRenderGrace();
        _stairPreviewTileBounds.Clear();
        ClearZLevelCompositeState();
    }

    private readonly record struct StairPreviewOrigin(Vector2 Position, Vector2 ViewerPosition);

    internal sealed class ZLevelRenderDebugStats
    {
        public int Sequence;
        public bool UsedZRender;
        public bool BasePassRendered;
        public int RequestedScale;
        public int AppliedScale;
        public string SkipReason = "not rendered yet";
        public MapId BaseMapId = MapId.Nullspace;
        public EntityUid? BaseMapUid;
        public Box2 ViewportWorldAabb;
        public float ViewportWorldArea;
        public Vector2 ZRenderOffsetPerDepth;
        public int MaxDepth;
        public int LookUpDepth;
        public int LowestDepth;
        public bool ViewerLookUp;
        public bool StairPreviewUp;
        public bool OpeningQueryRan;
        public bool OpeningQueryReused;
        public bool OpeningQueryFoundOpening;
        public bool OpeningQueryConservativeNoBounds;
        public bool OpeningBoundsTruncated;
        public int OpeningsBeforeLos;
        public int OpeningLosChecks;
        public int OpeningsAfterLos;
        public int OpeningsRemovedByLos;
        public bool OpeningLosConservativeFallback;
        public string OpeningLosMode = "none";
        public float OpeningAreaBeforeLos;
        public float OpeningAreaAfterLos;
        public bool VisibleCurrentOpenings;
        public bool HasLowerMap;
        public bool LowerSuppressedByOpeningGate;
        public bool LowerRenderGraceActive;
        public int LowerRenderGraceLowestDepth;
        public float LowerRenderGraceSeconds;
        public double LowerRenderGraceRemainingMs;
        public int LowerDepthsChecked;
        public int LowerDepthsWithMaps;
        public int LowerDepthBreakDepth;
        public int LowerPassesRendered;
        public int LowerRegions;
        public int ReusedLowerPasses;
        public int ReusedDeepPasses;
        public int ReusedStaticPasses;
        public int UpperPassesRendered;
        public int StairPreviewCompositesRendered;
        public int StairPreviewTilesExamined;
        public int StairPreviewTilesVisible;
        public int StairPreviewLosChecks;
        public int SpriteCullCandidates;
        public int AdaptiveCullSkips;
        public long SecondaryPixels;
        public long FullSizePixels;
        public long DeepCropPixelsSaved;
        public double LowerCopyMs;
        public int SpritesCulled;
        public double TotalRenderMs;
        public double OpeningQueryTotalMs;
        public double CurrentOpeningQueryMs;
        public double OpeningLosMs;
        public double LowerDepthDiscoveryMs;
        public double LowerDepthOpeningQueryMs;
        public int LowerDepthOpeningLosChecks;
        public double LowerRenderMs;
        public double BaseRenderMs;
        public double UpperRenderMs;
        public double StairPreviewRenderMs;
        public readonly List<int> LowerRenderedDepths = new();

        public void Reset(int requestedScale, int appliedScale)
        {
            RequestedScale = requestedScale;
            AppliedScale = appliedScale;
            Sequence++;
            UsedZRender = false;
            BasePassRendered = false;
            SkipReason = "not rendered yet";
            BaseMapId = MapId.Nullspace;
            BaseMapUid = null;
            ViewportWorldAabb = default;
            ViewportWorldArea = 0f;
            ZRenderOffsetPerDepth = Vector2.Zero;
            MaxDepth = 0;
            LookUpDepth = 0;
            LowestDepth = 0;
            ViewerLookUp = false;
            StairPreviewUp = false;
            OpeningQueryRan = false;
            OpeningQueryReused = false;
            OpeningQueryFoundOpening = false;
            OpeningQueryConservativeNoBounds = false;
            OpeningBoundsTruncated = false;
            OpeningsBeforeLos = 0;
            OpeningLosChecks = 0;
            OpeningsAfterLos = 0;
            OpeningsRemovedByLos = 0;
            OpeningLosConservativeFallback = false;
            OpeningLosMode = "none";
            OpeningAreaBeforeLos = 0f;
            OpeningAreaAfterLos = 0f;
            VisibleCurrentOpenings = false;
            HasLowerMap = false;
            LowerSuppressedByOpeningGate = false;
            LowerRenderGraceActive = false;
            LowerRenderGraceLowestDepth = 0;
            LowerRenderGraceSeconds = 0f;
            LowerRenderGraceRemainingMs = 0d;
            LowerDepthsChecked = 0;
            LowerDepthsWithMaps = 0;
            LowerDepthBreakDepth = 0;
            LowerPassesRendered = 0;
            LowerRegions = ReusedLowerPasses = ReusedDeepPasses = ReusedStaticPasses = 0;
            UpperPassesRendered = 0;
            StairPreviewCompositesRendered = 0;
            StairPreviewTilesExamined = 0;
            StairPreviewTilesVisible = 0;
            StairPreviewLosChecks = 0;
            SpriteCullCandidates = 0;
            AdaptiveCullSkips = 0;
            SecondaryPixels = FullSizePixels = DeepCropPixelsSaved = 0;
            LowerCopyMs = 0;
            SpritesCulled = 0;
            TotalRenderMs = 0d;
            OpeningQueryTotalMs = 0d;
            CurrentOpeningQueryMs = 0d;
            OpeningLosMs = 0d;
            LowerDepthDiscoveryMs = 0d;
            LowerDepthOpeningQueryMs = 0d;
            LowerDepthOpeningLosChecks = 0;
            LowerRenderMs = 0d;
            BaseRenderMs = 0d;
            UpperRenderMs = 0d;
            StairPreviewRenderMs = 0d;
            LowerRenderedDepths.Clear();
        }
    }

    public sealed class ZEye : Robust.Shared.Graphics.Eye
    {
        private readonly List<Box2> _visibleEntityIndicatorBounds = new();

        public Robust.Shared.Graphics.IEye? SourceEye;
        public int LowestDepth;
        public int Depth;
        public int HighestDepth;
        public MapId BaseMapId;
        public MapId WeatherSourceMapId;
        public Vector2 VisualZOffset;
        public bool BlurCurrentLevel;
        /// <summary>Last pass drawn onto the viewport.</summary>
        public bool IsFinalPass;
        public bool ApplyZLevelBlur = true;
        public bool UseOrdnanceCameraBlur;
        public Box2? CroppedBounds;

        public IReadOnlyList<Box2> VisibleEntityIndicatorBounds => _visibleEntityIndicatorBounds;
        public bool DrawVisibleEntityIndicators { get; private set; }

        public void ConfigureVisibleEntityIndicators(bool enabled, List<Box2> visibilityBounds)
        {
            _visibleEntityIndicatorBounds.Clear();

            if (!enabled || visibilityBounds.Count == 0)
            {
                DrawVisibleEntityIndicators = false;
                return;
            }

            _visibleEntityIndicatorBounds.AddRange(visibilityBounds);
            DrawVisibleEntityIndicators = true;
        }
    }

}

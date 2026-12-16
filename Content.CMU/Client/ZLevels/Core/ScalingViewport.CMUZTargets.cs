using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Maths;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    private readonly LowerSlice[] _lowerSlices = [new(), new()];
    private readonly List<Box2> _projectedOpenings = new();
    private CMUZRenderRegion _previewRegion;
    private Texture? _copySource;
    private UIBox2 _copyDestination;
    private IRenderHandle? _compositeHandle;
    private Action? _drawLower;
    private float _secondaryScale;
    private bool _crop;

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _cfg.OnValueChanged(CCVars.ViewportSharpnessStrength, OnSharpnessStrengthChanged, true);
    }

    protected override void ExitedTree()
    {
        _cfg.UnsubValueChanged(CCVars.ViewportSharpnessStrength, OnSharpnessStrengthChanged);
        InvalidateViewport();
        _nextRenderAt = TimeSpan.Zero;
        base.ExitedTree();
    }

    private int PlanLowerRegions(IClydeViewport source, int lowestDepth)
    {
        var openings = _zRenderPlan.BaseOpenings.Bounds;
        var padding = 32 + (int) MathF.Ceiling(-lowestDepth * 4 / _secondaryScale);
        var previous = _lowerSlices[0].Region;
        var matrix = source.GetWorldToLocalMatrix();
        var region = _crop
            ? CMUZRenderRegion.Fit(source.Size, _secondaryScale, matrix, openings, padding, previous.Extent)
            : CMUZRenderRegion.Full(source.Size, _secondaryScale);

        // During a brief edge crossing keep the last small targets instead of allocating
        // and clearing a full viewport for one frame. A sealed tile window bypasses grace.
        if (_crop && openings.Count == 0 && previous.Pixels != 0 && LowerRenderGracePending())
            return _lowerSlices[1].Region.Pixels > 0 ? 2 : 1;

        if (_crop && _cfg.GetCVar(CMUZRenderSettings.SplitRegions) &&
            CMUZRenderRegion.TrySplit(source.Size, _secondaryScale, matrix, openings, padding, region,
                out var first, out var second, _projectedOpenings))
        {
            _lowerSlices[0].Region = first;
            _lowerSlices[1].Region = second;
            return 2;
        }

        _lowerSlices[0].Region = region;
        if (_lowerSlices[1].Region.Pixels > 0)
            _lowerSlices[1].Dispose();
        return 1;
    }

    private IClydeViewport PrepareTarget(IClydeViewport source, ref IClydeViewport? target,
        CMUZRenderRegion region, string name)
    {
        if (target == null || target.Size != region.Target)
        {
            target?.Dispose();
            target = _clyde.CreateViewport(region.Target,
                new TextureSampleParameters { Filter = StretchMode == ScalingViewportStretchMode.Bilinear },
                name);
        }

        target.RenderScale = source.RenderScale * region.Scale;
        return target;
    }

    private void BlitLower(IRenderHandle handle, Texture texture, IRenderTarget target, UIBox2 destination, bool clear)
    {
        var start = _zRenderDiagnostics ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        _compositeHandle = handle;
        _copySource = texture;
        _copyDestination = destination;
        try
        {
            handle.RenderInRenderTarget(target, _drawLower ??= DrawLowerStack, clear ? Color.Black : null);
        }
        finally
        {
            _copySource = null;
            _compositeHandle = null;
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.LowerCopyMs += GetElapsedMilliseconds(start);
        }
    }

    private void DrawLowerStack()
    {
        var handle = _compositeHandle!;
        var screen = handle.DrawingHandleScreen;
        var modulate = screen.Modulate;
        try
        {
            // Clyde restores the caller's scissor, transform and shader after the target callback.
            handle.SetScissor(null);
            screen.SetTransform(Matrix3x2.Identity);
            screen.UseShader(null);
            screen.Modulate = Color.White;
            screen.DrawTextureRect(_copySource!, _copyDestination);
        }
        finally
        {
            screen.Modulate = modulate;
        }
    }
}

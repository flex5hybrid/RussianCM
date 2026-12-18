using System.Numerics;
using Content.Client.Stylesheets;
using Content.Shared.CMU14.Lobby;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Utility;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

/// <summary>Read-only map of the colony. All input and annotations stay on this client.</summary>
public sealed partial class CmuSurfacePlot : Control
{
    private readonly IResourceCache _cache = IoCManager.Resolve<IResourceCache>();
    private Font _font;
    private Font _siteFont;
    private readonly List<UIBox2> _occupied = new();
    private static readonly string[] Letters = ["A", "B", "C", "D", "E", "F", "G", "H"];
    private static readonly string[] Numbers = ["1", "2", "3", "4", "5", "6", "7", "8"];
    private CmuSurveyModel _model = default!;
    private CmuSurveyCamera Camera => _model.Camera;
    private Texture? _map;
    private Vector2? _down;
    private Vector2? _cursor;
    private Vector2 _previous;
    private bool _panning;
    private bool _navigating;
    private readonly List<(UIBox2 Rect, CmuSurveySite Site)> _hits = new();
    private UIBox2? _pointedLabel;

    internal bool Navigator { get; set; } = true;
    private Vector2 _approachOrigin;
    private float _approachRadius;
    private float _approachRemaining;
    private const float ApproachTime = 0.38f;

    internal void Approach(Vector2 origin, float radius)
    {
        _approachOrigin = origin;
        _approachRadius = radius;
        _approachRemaining = ApproachTime;
    }

    protected override void FrameUpdate(Robust.Shared.Timing.FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _approachRemaining = Math.Max(0, _approachRemaining - args.DeltaSeconds);
    }

    internal event Action? Changed;
    internal CmuSurveySite? Hovered { get; private set; }
    internal Vector2? CursorPoint => _map != null && _cursor is { } pos && !_navigating && !OverNavigator(pos) &&
        Camera.Unproject(pos) is var uv && CmuSurveyCamera.Inside(uv) ? uv : null;

    public CmuSurfacePlot()
    {
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
        _font = CmuLobbyFonts.Code(_cache, 10);
        _siteFont = CmuLobbyFonts.Strong(_cache, 12);
        OnResized += Fit;
    }

    protected override void StylePropertiesChanged()
    {
        base.StylePropertiesChanged();
        _font = StylePropertyDefault("font", _font);
        _siteFont = StylePropertyDefault("plot-label", _siteFont);
        _captions.Clear();
        _pointedLabel = null;
    }

    internal bool Load(CmuSurveyModel model)
    {
        _model = model;
        _map = null;
        CancelInput();
        _captions.Clear();
        if (model.Texture is not { Length: > 0 } path ||
            !_cache.TryGetResource<TextureResource>(new ResPath(path), out var res))
            return false;
        _map = res.Texture;
        Fit();
        return true;
    }

    private void Fit()
    {
        if (_map == null)
            return;
        Camera.Resize(Size, _map.Size);
        RefreshOverlay();
    }

    internal void Magnify(float factor)
    {
        Camera.Magnify(factor, Size / 2);
        _approachRemaining = 0;
        RefreshOverlay();
    }

    internal void Jump(Vector2 point, float zoom)
    {
        Camera.Focus(point, zoom);
        _approachRemaining = 0;
        RefreshOverlay();
    }

    internal void RefreshOverlay()
    {
        _hits.Clear();
        UpdatePointer();
    }

    private void UpdatePointer(bool notify = true)
    {
        Hovered = SiteAtPointer();
        if (notify)
            Changed?.Invoke();
    }

    private CmuSurveySite? SiteAtPointer()
    {
        _pointedLabel = null;
        if (_map == null || !_model.Labels || _navigating || _panning ||
            _cursor is not { } cursor || OverNavigator(cursor))
            return null;

        // Captions are also hit targets, even in the margin or within the extra
        // click padding of a neighbouring symbol.
        foreach (var (rect, site) in _hits)
        {
            if (!rect.Contains(cursor * UIScale) || !_model.Visible(site))
                continue;
            _pointedLabel = rect;
            return site;
        }

        CmuSurveySite? nearest = null;
        var best = 12f * 12f;
        foreach (var site in _model.Sites)
        {
            if (!_model.Visible(site))
                continue;
            var p = Camera.Project(site.Position);
            var d = Vector2.DistanceSquared(p, cursor);
            if (d >= best || p.X < 0 || p.X > Width || p.Y < 0 || p.Y > Height || OverNavigator(p))
                continue;
            nearest = site;
            best = d;
        }
        return nearest;
    }

    protected override void MouseWheel(GUIMouseWheelEventArgs args)
    {
        base.MouseWheel(args);
        if (_map == null || args.Delta.Y == 0)
            return;
        _approachRemaining = 0;
        _cursor = args.RelativePosition;
        if (_down.HasValue)
            _panning = true;
        var anchor = OverNavigator(args.RelativePosition) ? Size / 2 : args.RelativePosition;
        Camera.Magnify(MathF.Pow(1.3f, args.Delta.Y), anchor);
        RefreshOverlay();
        args.Handle();
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        _approachRemaining = 0;
        if (_map == null)
            return;
        if (args.Function == EngineKeyFunctions.UIRightClick)
        {
            _down = null;
            _navigating = _panning = false;
            if (_model.Routing)
                _model.Undo();
            else
                _model.Clear();
            RefreshOverlay();
            args.Handle();
        }
        else if (args.Function == EngineKeyFunctions.UIClick)
        {
            _cursor = _down = _previous = args.RelativePosition;
            _panning = false;
            _navigating = OverNavigator(_previous);
            if (_navigating)
                Navigate(_previous);
            args.Handle();
        }
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        if (_map == null)
            return;
        var pos = args.RelativePosition;
        _cursor = pos;
        if (_navigating)
        {
            Navigate(pos);
            return;
        }
        if (_down is { } start)
        {
            _panning |= Vector2.DistanceSquared(pos, start) > 16;
            if (_panning)
            {
                Camera.Pan(pos - _previous);
                _previous = pos;
                _hits.Clear();
            }
        }
        UpdatePointer();
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function != EngineKeyFunctions.UIClick || _down is not { } start)
            return;

        var click = !_panning && !_navigating && Vector2.DistanceSquared(start, args.RelativePosition) <= 16;
        _down = null;
        _panning = _navigating = false;
        _cursor = args.RelativePosition;
        UpdatePointer(false);
        if (click)
        {
            if (Hovered is { } site)
                _model.SelectSite(site);
            else if (CursorPoint is { } uv)
                _model.Mark(uv);
        }
        Changed?.Invoke();
        args.Handle();
    }

    private void CancelInput()
    {
        _down = _cursor = null;
        _approachRemaining = 0;
        _panning = _navigating = false;
        Hovered = null;
        _pointedLabel = null;
        _hits.Clear();
    }

    protected override void ControlFocusExited()
    {
        base.ControlFocusExited();
        _down = null;
        _panning = _navigating = false;
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _cursor = null;
        Hovered = null;
        Changed?.Invoke();
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);
        if (!newVisible)
            CancelInput();
    }

    private Vector2 Pixel(Vector2 p) => Camera.Project(p) * UIScale;

    protected override void Draw(DrawingHandleScreen h)
    {
        var sz = (Vector2) PixelSize;
        h.DrawRect(new UIBox2(Vector2.Zero, sz), Ink.Void);
        if (_map == null || Width < 40 || Height < 40)
            return;

        // Ease a scan of the surface out of the globe at its actual screen position.
        // The live camera stays at its final coordinates. Input cancels the reveal immediately.
        if (_approachRemaining > 0)
        {
            var t = _approachRemaining / ApproachTime;
            var weight = t * t * (3 - 2 * t);
            var end = sz / 2;
            var start = Vector2.Clamp((_approachOrigin - GlobalPosition) * UIScale, sz * 0.18f, sz * 0.82f);
            var factor = Math.Clamp(1.45f * _approachRadius * UIScale / sz.X, 0.2f, 0.75f);
            var extent = end * (1 - weight * (1 - factor));
            var mid = Vector2.Lerp(end, start, weight);
            var transform = h.GetTransform();
            try
            {
                h.SetTransform(Matrix3x2.CreateTranslation(-end) *
                    Matrix3x2.CreateScale(extent.X / end.X) * Matrix3x2.CreateTranslation(mid) * transform);
                DrawChart(h, sz, _map);
            }
            finally
            {
                h.SetTransform(transform);
            }
            h.DrawRect(new UIBox2(mid - extent, mid + extent), Ink.TextBright.WithAlpha(weight), false);
            return;
        }

        DrawChart(h, sz, _map);
    }

    private void DrawChart(DrawingHandleScreen h, Vector2 sz, Texture map)
    {
        var rect = new UIBox2(Pixel(Vector2.Zero), Pixel(Vector2.One));
        var scale = UIScale;
        var dim = Ink.TextDim;
        var bright = Ink.TextBright;
        _occupied.Clear();
        var step = 28 * scale;
        for (var x = 0f; x < sz.X; x += step)
            h.DrawLine(new Vector2(x, 0), new Vector2(x, sz.Y), dim.WithAlpha(0.1f));
        for (var y = 0f; y < sz.Y; y += step)
            h.DrawLine(new Vector2(0, y), new Vector2(sz.X, y), dim.WithAlpha(0.1f));
        h.DrawTextureRect(map, rect);
        h.DrawRect(rect, dim, false);

        if (_model.Grid)
        {
            DrawScale(h);
            var line = bright.WithAlpha(0.24f);
            for (var i = 0; i < 8; i++)
            {
                var at = Pixel(new Vector2(i / 8f));
                var mid = Pixel(new Vector2((i + 0.5f) / 8));
                h.DrawLine(new Vector2(at.X, rect.Top), new Vector2(at.X, rect.Bottom), line);
                h.DrawLine(new Vector2(rect.Left, at.Y), new Vector2(rect.Right, at.Y), line);
                if (mid.X > 17 * scale && mid.X < sz.X - 8 * scale)
                    GridIndex(new Vector2(mid.X - 7 * scale, 0), Letters[i]);
                if (mid.Y > 24 * scale && mid.Y < sz.Y - 9 * scale)
                    GridIndex(new Vector2(0, mid.Y - 8 * scale), Numbers[i]);
            }

            void GridIndex(Vector2 corner, string index)
            {
                var size = h.GetDimensions(_font, index, scale);
                var bounds = UIBox2.FromDimensions(corner, size + new Vector2(6, 2) * scale);
                _occupied.Add(bounds);
                h.DrawRect(bounds, Ink.Void.WithAlpha(0.96f));
                h.DrawString(_font, corner + new Vector2(3, 1) * scale, index, scale, bright);
            }
        }

        if (_cursor is { } pos && CursorPoint.HasValue && !_panning)
        {
            var cursor = pos * scale;
            var beam = bright.WithAlpha(0.38f);
            h.DrawLine(new Vector2(cursor.X, 0), new Vector2(cursor.X, sz.Y), beam);
            h.DrawLine(new Vector2(0, cursor.Y), new Vector2(sz.X, cursor.Y), beam);
        }

        _hits.Clear();
        if (Inset is { } inset)
            _occupied.Add(new UIBox2((inset.TopLeft - new Vector2(6)) * scale, (inset.BottomRight + new Vector2(6)) * scale));

        DrawSegments(h);
        DrawMarkers(h);
        if (Inset is { } box)
            DrawNavigator(h, box, map);
    }
}

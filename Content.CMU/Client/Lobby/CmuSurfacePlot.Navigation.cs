using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CmuSurfacePlot
{
    private UIBox2? Inset => Navigator && _map != null ? NavigatorBounds(Size, Camera.Tiles, Camera.Zoom) : null;
    private static readonly int[] ScaleSteps = [1, 2, 5, 10, 20, 50, 100, 200, 500];
    private int _scaleTiles;
    private string _scaleCaption = "";
    private int _distanceTiles = -1;
    private string _distanceCaption = "";

    // The inset uses logical units for input. It always contains the entire texture.
    internal static UIBox2? NavigatorBounds(Vector2 view, Vector2 tiles, float zoom)
    {
        if (zoom < 2 || view.X < 340 || view.Y < 240 || tiles.X <= 0 || tiles.Y <= 0)
            return null;

        var fit = Vector2.Min(view * 0.24f, new Vector2(156, 116)) / tiles;
        var extent = tiles * MathF.Min(fit.X, fit.Y);
        if (extent.X < 38 || extent.Y < 38)
            return null;
        var corner = view - new Vector2(10);
        return new UIBox2(corner - extent, corner);
    }

    private bool OverNavigator(Vector2 p) => Inset is { } box &&
        new UIBox2(box.TopLeft - new Vector2(4), box.BottomRight + new Vector2(4)).Contains(p);

    internal static Vector2 NavigatorPoint(UIBox2 box, Vector2 p)
        => Vector2.Clamp((p - box.TopLeft) / box.Size, Vector2.Zero, Vector2.One);

    private void DrawScale(DrawingHandleScreen h)
    {
        if (Width < 420 || Height < 235)
            return;
        var scale = UIScale;
        var tile = Camera.Extent.X / Camera.Tiles.X;
        var count = 1;
        foreach (var n in ScaleSteps)
        {
            if (tile * n > 92)
                break;
            count = n;
        }
        if (count != _scaleTiles)
        {
            _scaleTiles = count;
            _scaleCaption = Loc.GetString("cmu-survey-distance", ("tiles", count));
        }
        var width = count * tile;
        if (width > 120)
            return;

        var pos = new Vector2(6, Height - 20) * scale;
        var box = UIBox2.FromDimensions(pos, new Vector2(width + 39, 19) * scale +
            Vector2.UnitX * h.GetDimensions(_font, _scaleCaption, scale).X);
        _occupied.Add(box);
        h.DrawRect(box, Ink.Void.WithAlpha(0.92f));
        var ink = Ink.TextBright;
        h.DrawString(_font, pos + new Vector2(4, 1) * scale, "N", scale, ink);
        var tip = pos + new Vector2(17, 4) * scale;
        h.DrawLine(tip, tip + Vector2.UnitY * (11 * scale), ink);
        h.DrawLine(tip, tip + new Vector2(-3, 4) * scale, ink);
        h.DrawLine(tip, tip + new Vector2(3, 4) * scale, ink);
        var left = pos + new Vector2(26, 12) * scale;
        var right = left + Vector2.UnitX * (width * scale);
        h.DrawLine(left, right, ink);
        h.DrawLine(left, left - Vector2.UnitY * (6 * scale), ink);
        h.DrawLine(right, right - Vector2.UnitY * (6 * scale), ink);
        h.DrawString(_font, pos + new Vector2(width + 32, 1) * scale, _scaleCaption, scale, ink);
    }

    internal void FrameRoute()
    {
        if (_model.Route.Count == 0)
            return;

        var min = Vector2.One;
        var max = Vector2.Zero;
        foreach (var point in _model.Route)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        var span = Vector2.Max((max - min) * (Camera.Extent / Camera.Zoom), Vector2.One);
        var fit = (Size - new Vector2(96, 76)) / span;
        Jump((min + max) / 2, MathF.Min(fit.X, fit.Y));
    }

    private void Navigate(Vector2 p)
    {
        if (Inset is not { } box)
            return;
        Camera.Focus(NavigatorPoint(box, p), Camera.Zoom);
        RefreshOverlay();
    }

    private void DrawNavigator(DrawingHandleScreen h, UIBox2 box, Texture map)
    {
        var scale = UIScale;
        var rect = new UIBox2(box.TopLeft * scale, box.BottomRight * scale);
        var frame = new UIBox2(rect.TopLeft - new Vector2(4) * scale, rect.BottomRight + new Vector2(4) * scale);
        var active = _navigating || _cursor is { } mouse && OverNavigator(mouse);
        h.DrawRect(frame, Ink.Void);
        h.DrawRect(frame, active ? Ink.Caution : Ink.TextDim, false);
        h.DrawTextureRect(map, rect);
        h.DrawRect(rect, Ink.Void.WithAlpha(0.42f));

        Vector2 At(Vector2 p) => rect.TopLeft + rect.Size * Vector2.Clamp(p, Vector2.Zero, Vector2.One);

        var window = new UIBox2(At(Camera.Unproject(Vector2.Zero)), At(Camera.Unproject(Size)));
        h.DrawRect(window, Ink.Accent.WithAlpha(0.2f));
        h.DrawRect(window, Ink.TextBright, false);
        var ink = Ink.Caution;
        if (_model.Routing)
        {
            for (var i = 0; i < _model.Route.Count; i++)
            {
                var at = At(_model.Route[i]);
                if (i > 0)
                    h.DrawLine(At(_model.Route[i - 1]), at, ink);
                h.DrawCircle(at, 2 * scale, ink);
            }
        }
        else if (_model.Pin is { } pin)
        {
            h.DrawCircle(At(pin), 2.5f * scale, ink);
            if (_model.End is { } end)
            {
                h.DrawLine(At(pin), At(end), ink);
                h.DrawCircle(At(end), 2.5f * scale, ink);
            }
        }
    }

    private Vector2? Preview => !_panning && !_navigating ? Hovered?.Position ?? CursorPoint : null;

    private void DrawSegments(DrawingHandleScreen h)
    {
        if (_model.Routing)
        {
            var route = _model.Route;
            for (var i = 1; i < route.Count; i++)
                Segment(h, route[i - 1], route[i], false);
            if (route.Count > 0 && !_model.AtLimit && Preview is { } point)
                Segment(h, route[^1], point, true);
        }
        else if (_model.Pin is { } pin && (_model.Measure || _model.End != null) && (_model.End ?? Preview) is { } end)
            Segment(h, pin, end, _model.End == null);
    }

    // Clip before dividing the preview into dashes. At 12x zoom most of a long leg
    // may be outside the viewport. The distance readout still uses the full leg.
    internal static bool ClipLeg(Vector2 size, ref Vector2 a, ref Vector2 b)
    {
        var delta = b - a;
        var low = 0f;
        var high = 1f;
        if (!Slab(a.X, delta.X, size.X) || !Slab(a.Y, delta.Y, size.Y))
            return false;
        b = a + delta * high;
        a += delta * low;
        return true;

        bool Slab(float at, float step, float max)
        {
            if (MathF.Abs(step) < 0.0001f)
                return at >= 0 && at <= max;
            var start = -at / step;
            var end = (max - at) / step;
            low = MathF.Max(low, MathF.Min(start, end));
            high = MathF.Min(high, MathF.Max(start, end));
            return low <= high;
        }
    }

    private void Segment(DrawingHandleScreen h, Vector2 from, Vector2 to, bool preview)
    {
        var a = Pixel(from);
        var b = Pixel(to);
        var scale = UIScale;
        if (!ClipLeg((Vector2) PixelSize, ref a, ref b))
            return;
        var length = Vector2.Distance(a, b);
        if (length < 2 * scale)
            return;
        var direction = (b - a) / length;
        var side = new Vector2(-direction.Y, direction.X) * scale;
        var color = preview ? Ink.TextBright : Ink.Caution;
        var shadow = Ink.Void;
        if (preview)
        {
            for (var i = 0f; i < length; i += 10 * scale)
                Stroke(a + direction * i, a + direction * Math.Min(i + 6 * scale, length));
        }
        else
            Stroke(a, b);

        if (_model.Routing && length > 38 * scale)
        {
            var count = 1 + (int) (length / (150 * scale));
            for (var i = 0; i < count; i++)
            {
                var tip = a + direction * (length * (i + 0.5f) / count + 4 * scale);
                var tail = tip - direction * (7 * scale);
                Stroke(tip, tail + side * 4);
                Stroke(tip, tail - side * 4);
            }
        }

        void Stroke(Vector2 p, Vector2 q)
        {
            h.DrawLine(p - side, q - side, shadow);
            h.DrawLine(p + side, q + side, shadow);
            h.DrawLine(p, q, color);
        }
    }

    private void DrawDistance(DrawingHandleScreen h)
    {
        Vector2 from;
        Vector2 to;
        if (_model.Routing && _model.Route.Count > 0 && !_model.AtLimit && Preview is { } target)
        {
            from = _model.Route[^1];
            to = target;
        }
        else if (_model.Measure && _model.Pin is { } pin && (_model.End ?? Preview) is { } end)
        {
            from = pin;
            to = end;
        }
        else
            return;

        var tiles = (int) MathF.Round(Camera.Distance(from, to));
        if (tiles == 0)
            return;
        if (tiles != _distanceTiles)
        {
            _distanceTiles = tiles;
            _distanceCaption = Loc.GetString("cmu-survey-distance", ("tiles", tiles));
        }
        var a = Pixel(from);
        var b = Pixel(to);
        if (ClipLeg((Vector2) PixelSize, ref a, ref b))
            Caption(h, Vector2.Lerp(a, b, 0.6f), _distanceCaption, Ink.Caution, true);
    }
}

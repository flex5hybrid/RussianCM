using System.Numerics;
using Content.Shared.CMU14.Lobby;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CmuSurfacePlot
{
    private readonly List<CmuSurveySite> _visibleSites = new();
    private readonly List<UIBox2> _badges = new();
    private readonly Dictionary<(string Name, bool Code), (string Text, Vector2 Size)> _captions = new();
    private (float Width, float Scale) _captionView;
    private static readonly string[] Waypoints = CreateNumbers();

    private static string[] CreateNumbers()
    {
        var result = new string[CmuSurveyModel.MaxRoute];
        for (var i = 0; i < result.Length; i++)
            result[i] = (i + 1).ToString();
        return result;
    }

    private bool OnScreen(Vector2 p) => p.X >= 0 && p.X <= PixelWidth && p.Y >= 0 && p.Y <= PixelHeight &&
        !OverNavigator(p / UIScale);

    private void DrawMarkers(DrawingHandleScreen h)
    {
        var scale = UIScale;
        if (_captionView != (Width, scale))
        {
            _captionView = (Width, scale);
            _captions.Clear();
        }

        _visibleSites.Clear();
        _badges.Clear();
        // Reserve every symbol before placing any text. This also lets the selected
        // label take priority over the ordinary labels in dense areas.
        if (_model.Labels)
        {
            foreach (var site in _model.Sites)
            {
                var p = Pixel(site.Position);
                if (!_model.Visible(site) || !OnScreen(p))
                    continue;

                _visibleSites.Add(site);
                DrawSiteSymbol(h, p, site.Kind, scale);
                var half = new Vector2(site.Kind == CmuSurveyKind.Area ? 5 : 8) * scale;
                _occupied.Add(new UIBox2(p - half, p + half));
            }
        }

        var gov = _model.Level == 0 ? _model.Base(true) : null;
        var op = _model.Level == 0 ? _model.Base(false) : null;
        if (gov is { } g)
            BaseFlag(Pixel(g), Ink.Accent);
        if (op is { } o)
            BaseFlag(Pixel(o), Ink.Alert);

        if (_model.Routing)
        {
            for (var i = 0; i < _model.Route.Count; i++)
            {
                var stop = _model.Route[i];
                Badge(h, Pixel(stop), Waypoints[i], i == _model.Waypoint);
            }
        }
        else if (_model.Pin is { } pin)
        {
            Badge(h, Pixel(pin), "A", true);
            if (_model.End is { } end)
                Badge(h, Pixel(end), "B", true);
        }

        if (Hovered is { } hover)
        {
            var at = Pixel(hover.Position);
            var half = new Vector2(11 * scale);
            h.DrawRect(new UIBox2(at - half, at + half), Ink.TextBright, false);
            Caption(h, at, hover.Name, SiteColor(hover.Kind), true, hover);
        }
        if (_model.Selected is { } selected && selected != Hovered && _visibleSites.Contains(selected))
            Caption(h, Pixel(selected.Position), selected.Name, SiteColor(selected.Kind), true, selected);
        DrawDistance(h);
        if (gov is { } point)
            Caption(h, Pixel(point), "GOVFOR  /  " + CmuSurveyModel.Unit(_model.Info.Govfor), Ink.Accent, true);
        if (op is { } rival)
            Caption(h, Pixel(rival), "OPFOR  /  " + CmuSurveyModel.Unit(_model.Info.Opfor), Ink.Alert, true);

        if (!_model.Routing && _model.Pin is { } start && _model.SiteName is { Length: > 0 } name &&
            _model.Selected?.Position != start && Hovered?.Position != start)
            Caption(h, Pixel(start), name, Ink.Caution, true);

        if (_model.Routing && Camera.Zoom >= 1.5f)
        {
            for (var i = 0; i < _model.Route.Count; i++)
            {
                var stop = _model.Route[i];
                if (_model.RouteNames[i].Length > 0 && _model.Selected?.Position != stop && Hovered?.Position != stop)
                    Caption(h, Pixel(stop), _model.RouteNames[i], Ink.Caution, false);
            }
        }

        foreach (var site in _visibleSites)
        {
            if (site == Hovered || site == _model.Selected || OnPlan(site.Position))
                continue;
            // On Z0 the landing zones and public services have priority over ladder IDs.
            // Isolating a category or hovering always brings its captions back.
            if (_model.Filter == null && _model.Level == 0 && _visibleSites.Count > 7)
            {
                var minimum = site.Kind switch
                {
                    CmuSurveyKind.Landing or CmuSurveyKind.Medical or CmuSurveyKind.Command => 1f,
                    CmuSurveyKind.Transit => 2f,
                    _ => 1.5f,
                };
                if (Camera.Zoom < minimum)
                    continue;
            }
            Caption(h, Pixel(site.Position), site.Name, SiteColor(site.Kind), false, site);
        }

        void BaseFlag(Vector2 p, Color color)
        {
            if (!OnScreen(p))
                return;
            var box = new UIBox2(p + new Vector2(-3, -15) * scale, p + new Vector2(11, 2) * scale);
            _occupied.Add(box);
            h.DrawRect(box, Ink.Void);
            h.DrawRect(new UIBox2(p + new Vector2(-1, -13) * scale, p + new Vector2(9, -7) * scale), color);
            h.DrawLine(p - Vector2.UnitY * 13 * scale, p, color);
        }
    }

    private bool OnPlan(Vector2 p)
    {
        if (!_model.Routing)
            return _model.Pin == p;
        for (var i = 0; i < _model.Route.Count; i++)
        {
            if (_model.Route[i] == p)
                return true;
        }
        return false;
    }

    private void Badge(DrawingHandleScreen h, Vector2 p, string text, bool selected)
    {
        if (!OnScreen(p))
            return;
        var scale = UIScale;
        var size = h.GetDimensions(_font, text, scale);
        var half = Vector2.Max(size / 2 + new Vector2(3, 1) * scale, new Vector2(9 * scale));
        var view = new UIBox2(Vector2.Zero, (Vector2) PixelSize);
        var center = Vector2.Clamp(p, half, Vector2.Max(half, view.Size - half));
        var box = new UIBox2(center - half, center + half);
        foreach (var other in _badges)
        {
            if (!other.Intersects(box))
                continue;
            if (TryPlaceCaption(p, box.Size, view, _badges, 13 * scale, out var shifted))
            {
                box = shifted;
                h.DrawLine(p, box.Center, Ink.Caution);
            }
            break;
        }
        _badges.Add(box);
        _occupied.Add(box);
        var amber = Ink.Caution;
        h.DrawRect(box, selected ? amber : Ink.Void);
        h.DrawRect(box, selected ? Ink.Void : amber, false);
        h.DrawString(_font, box.Center - size / 2, text, scale, selected ? Ink.Void : amber);
    }

    private void Caption(DrawingHandleScreen h, Vector2 anchor, string name, Color color, bool priority,
        CmuSurveySite? site = null)
    {
        if (!OnScreen(anchor))
            return;
        var scale = UIScale;
        // The same site can appear as a place name and as a route annotation.
        // Keep each hit box in sync with the face used to draw that annotation.
        var code = site?.Kind == CmuSurveyKind.Transit || name == _distanceCaption;
        var font = code ? _font : _siteFont;
        if (!_captions.TryGetValue((name, code), out var label))
        {
            var text = LobbyCaption.Fit(name, font, Math.Min(Width - 18, 256), scale);
            label = (text, h.GetDimensions(font, text, scale) + new Vector2(10, 4) * scale);
            // Leg lengths can change on every mouse move. Cache only stable chart text.
            if (name != _distanceCaption)
                _captions[(name, code)] = label;
        }

        var pad = new Vector2(3 * scale);
        var view = new UIBox2(pad, (Vector2) PixelSize - pad);
        var gap = (priority ? 14 : 10) * scale;
        UIBox2 box;
        if (site != null && site == Hovered && _pointedLabel is { } previous)
            box = previous;
        else if (!TryPlaceCaption(anchor, label.Size, view, _occupied, gap, out box))
        {
            if (!priority || !TryPlaceCaption(anchor, label.Size, view, _occupied, gap * 2.5f, out box))
                return;
            h.DrawLine(anchor, Vector2.Clamp(anchor, box.TopLeft, box.BottomRight), color);
        }

        _occupied.Add(new UIBox2(box.TopLeft - Vector2.One, box.BottomRight + Vector2.One));
        if (site != null)
            _hits.Add((box, site));
        var hover = site != null && site == Hovered;
        var backdrop = hover ? color : Ink.Void;
        h.DrawRect(box, backdrop);
        if (priority && !hover)
            h.DrawRect(box, color.WithAlpha(0.75f), false);
        h.DrawString(font, box.TopLeft + new Vector2(5, 2) * scale, label.Text, scale, hover ? Ink.Void : color);
    }

    private static readonly Vector2[] Directions =
    [
        -Vector2.UnitY, Vector2.UnitY, Vector2.UnitX, -Vector2.UnitX,
        new(1, -1), new(-1, -1), Vector2.One, -Vector2.One
    ];

    internal static bool TryPlaceCaption(Vector2 anchor, Vector2 size, UIBox2 view, List<UIBox2> occupied,
        float gap, out UIBox2 box)
    {
        box = default;
        if (size.X > view.Width || size.Y > view.Height)
            return false;

        var half = size / 2;
        foreach (var direction in Directions)
        {
            var desired = anchor + direction * (half + new Vector2(gap)) - half;
            var topLeft = Vector2.Clamp(desired, view.TopLeft, view.BottomRight - size);
            var candidate = UIBox2.FromDimensions(topLeft, size);
            var nearest = Vector2.Clamp(anchor, candidate.TopLeft, candidate.BottomRight);
            if (Vector2.DistanceSquared(anchor, nearest) < gap * gap * 0.99f)
                continue;

            var free = true;
            foreach (var used in occupied)
            {
                if (!used.Intersects(candidate))
                    continue;
                free = false;
                break;
            }
            if (!free)
                continue;
            box = candidate;
            return true;
        }
        return false;
    }
}

using System.Linq;
using System.Numerics;
using Content.Client.Stylesheets;
using Content.Shared.CMU14.Lobby;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CmuSurveyPanel
{
    private enum Page { Sites, Legend, Route }

    private Page _page;
    private CmuSurveySite? _arrival;
    private (int Level, Vector2? Point, CmuSurveySite? Site, bool Routing, int Stop, int Revision)? _card;
    private readonly List<Button> _rows = [];

    private sealed class Symbol(CmuSurveyKind kind) : Control
    {
        protected override void Draw(DrawingHandleScreen handle)
            => CmuSurfacePlot.DrawSiteSymbol(handle, (Vector2)PixelSize / 2, kind, UIScale);
    }

    private static string Category(CmuSurveyKind kind)
        => Loc.GetString("cmu-tac-kind-" + kind.ToString().ToLowerInvariant());

    private void ShowPage(Page page)
    {
        _page = page;
        Objects.Pressed = page == Page.Sites;
        Key.Pressed = page == Page.Legend;
        Stops.Pressed = page == Page.Route;
        Find.Visible = page == Page.Sites;
        ListSites();
    }

    private void SetCategory(CmuSurveyKind? category)
    {
        _model.Filter = category;
        if (category != null)
            _model.Labels = ShowLabels.Pressed = true;
        Filter.Text = "";
        ShowPage(Page.Sites);
        Surface.RefreshOverlay();
    }

    private void AddRow(string text, Action select, CmuSurveyKind? kind = null, bool active = false)
    {
        var font = _page == Page.Route || _page == Page.Sites && kind == CmuSurveyKind.Transit
            ? CmuLobbyFonts.Code(_cache, 10)
            : CmuLobbyFonts.Strong(_cache);
        var row = new Button
        {
            ToolTip = kind == null ? text : Category(kind.Value) + "  /  " + text,
            HorizontalExpand = true, MinHeight = 29, ClipText = true, Pressed = active,
            StyleClasses = { StyleNano.StyleClassCrtCommandCell },
        };
        if (kind is { } icon)
        {
            row.AddChild(new Symbol(icon)
            {
                MouseFilter = MouseFilterMode.Ignore, SetWidth = 21, HorizontalAlignment = HAlignment.Left,
            });
            row.Label.Margin = new Thickness(25, 0, 0, 0);
            // Keep the category hue on the icon and brighten its caption on the pressed fill.
            row.Label.FontColorOverride = Color.InterpolateBetween(CmuSurfacePlot.SiteColor(icon), Ink.TextBright, 0.45f);
        }
        row.Label.FontOverride = font;
        row.Label.Align = Label.AlignMode.Left;
        row.OnResized += () => row.Text = LobbyCaption.Fit(text, row.Label.FontOverride!, row.Width - (kind == null ? 20 : 44), row.UIScale);
        row.OnPressed += _ => select();
        _rows.Add(row);
        SiteList.AddChild(row);
    }

    private void ListSites()
    {
        _rows.Clear();
        SiteList.RemoveAllChildren();
        SiteScroll.SetScrollValue(Vector2.Zero);
        var sites = _model.Sites;
        switch (_page)
        {
            case Page.Legend:
                ListHeading.Text = Loc.GetString("cmu-tac-isolate");
                AddRow(Loc.GetString("cmu-tac-all") + "  /  " + sites.Count,
                    () => SetCategory(null), active: _model.Filter == null);
                foreach (var group in sites.GroupBy(site => site.Kind).OrderBy(g => g.Key))
                {
                    var kind = group.Key;
                    AddRow(Category(kind) + "  /  " + group.Count(), () => SetCategory(kind),
                        kind, _model.Filter == kind);
                }
                break;
            case Page.Route:
                ListHeading.Text = Loc.GetString("cmu-tac-legs");
                for (var i = 0; i < _model.Route.Count; i++)
                {
                    var index = i;
                    var point = _model.Route[i];
                    var distance = i == 0 ? Loc.GetString("cmu-tac-start") :
                        Tiles(_model.Camera.Distance(_model.Route[i - 1], point));
                    var text = $"{i + 1:00}  {CmuSurveyCamera.Sector(point)}  /  {distance}  {_model.RouteNames[i]}";
                    AddRow(text, () =>
                    {
                        _model.InspectWaypoint(index);
                        Surface.Jump(point, Math.Max(2.6f, _model.Camera.Zoom));
                    }, active: i == _model.Waypoint);
                }
                break;
            default:
                var query = Filter.Text.Trim();
                Reset.Disabled = query.Length == 0 && _model.Filter == null;
                foreach (var site in sites)
                {
                    var sector = CmuSurveyCamera.Sector(site.Position);
                    if (!_model.Visible(site) || !site.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                        !sector.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                        !Category(site.Kind).Contains(query, StringComparison.OrdinalIgnoreCase))
                        continue;
                    AddRow(sector + "  /  " + site.Name, () => Visit(site), site.Kind, site == _arrival);
                }
                ListHeading.Text = _model.Filter is { } filter
                    ? Category(filter) + "  /  " + _rows.Count
                    : Loc.GetString("cmu-survey-sites", ("count", _rows.Count));
                break;
        }
        if (_rows.Count == 0)
        {
            var id = _page == Page.Route ? "cmu-tac-first" : "cmu-survey-empty";
            SiteList.AddChild(new Label { Text = Loc.GetString(id), ClipText = true });
        }
        ListHeading.ToolTip = ListHeading.Text;
    }

    private void ShowCard()
    {
        var point = _model.End ?? _model.Pin;
        if (point.HasValue)
            _arrival = null;
        var selected = _model.Selected ?? _arrival;
        point ??= _arrival?.Position;
        var state = (_model.Level, point, selected, _model.Routing, _model.Waypoint, _model.RouteRevision);
        if (_card == state)
            return;
        _card = state;
        if (_page == Page.Route)
        {
            for (var i = 0; i < _rows.Count; i++)
                _rows[i].Pressed = i == _model.Waypoint;
        }

        Cross.Visible = selected?.TargetZ != null;
        ScopeRoute.Visible = !Cross.Visible && _model.Routing && _model.Route.Count > 1;
        if (selected?.TargetZ is { } destination)
            Cross.Text = Loc.GetString("cmu-tac-cross", ("level", Z(destination)));

        var floor = Z(_model.Level);
        SiteTitle.FontColorOverride = selected == null ? Ink.Accent : CmuSurfacePlot.SiteColor(selected.Kind);
        if (point == null)
        {
            SiteTitle.Text = floor + "   //   " + _model.Title;
            SiteInfo.Text = _model.Routing ? _routeHint : Loc.GetString("cmu-tac-summary",
                ("sites", _model.Sites.Count), ("lz", _model.Sites.Count(s => s.Landing)),
                ("stairs", _model.Sites.Count(s => s.TargetZ.HasValue)));
        }
        else
        {
            var prefix = _model.Routing ? $"{_model.Waypoint + 1:00}    " : "";
            var title = selected?.Name ?? Loc.GetString("cmu-tac-mark");
            SiteTitle.Text = $"{prefix}{floor}  /  {CmuSurveyCamera.Sector(point.Value)}   //   {title}";
            var kind = selected == null ? "" : Category(selected.Kind) + "    ";
            SiteInfo.Text = kind + ReferencePoint(point.Value, selected);
        }
        SiteTitle.ToolTip = SiteTitle.Text;
        SiteInfo.ToolTip = SiteInfo.Text;
    }

    private string ReferencePoint(Vector2 origin, CmuSurveySite? selected)
    {
        var camera = _model.Camera;
        // Ranges are geometric. They imply neither a walkable path nor control of the site.
        var candidates = _model.Sites.Where(s => s != selected && s.Position != origin);
        var nearest = candidates.OrderBy(s => s.Landing ? 0 : s.TargetZ.HasValue ? 1 : 2)
            .ThenBy(s => camera.Distance(origin, s.Position)).FirstOrDefault();
        if (nearest == null)
            return Loc.GetString("cmu-tac-local");
        var delta = (nearest.Position - origin) * camera.Tiles;
        var bearing = (int)MathF.Round(MathF.Atan2(delta.X, -delta.Y) * 180 / MathF.PI + 360) % 360;
        return Loc.GetString("cmu-tac-reference", ("name", nearest.Name),
            ("distance", Tiles(delta.Length())), ("bearing", $"{bearing:000}°"));
    }
}

using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Lobby;
using Content.Client.Stylesheets;
using Content.Shared.CMU14.Lobby;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    private readonly CmuSurveyModel _survey = new();
    private const string SurveyId = "surface";

    private void InitializeSurvey()
    {
        var marks = new OrbitMarks(Orbit, _survey);
        Orbit.AddChild(marks);
        Orbit.OverLanding = pos => marks.LandingAt(pos) != null;
        Reacquire.OnPressed += _ => Orbit.Rescan();
        Orbit.VesselRequested += side => OpenSurvey(side);
        Orbit.SurfaceRequested += cursor =>
        {
            var site = marks.LandingAt(cursor);
            OpenSurvey(site: site);
        };
        SurfaceMap.OnPressed += _ => OpenSurvey();
        GovPosition.OnPressed += _ => OpenSurvey(true);
        OpPosition.OnPressed += _ => OpenSurvey(false);
        Staging.OnResized += PaintStaging;
    }

    private void UpdateSurvey()
    {
        var info = _ticker?.LobbyOrbit ?? new LobbyOrbitInfo();
        CmuLobbySurveyPrototype? chart = null;
        if (info.MapId is { } id)
            IoCManager.Resolve<IPrototypeManager>().TryIndex(id, out chart);
        var mapChanged = _survey.Chart != chart || _survey.Info.MapId != info.MapId;
        var detailsChanged = _survey.Info != info || _survey.Title != Orbit.MapTitle;
        _survey.Update(info, Orbit.MapTitle, chart);
        var gov = CmuSurveyModel.Ship(info.Govfor);
        var op = CmuSurveyModel.Ship(info.Opfor);
        Orbit.SetSystem(info.MapId ?? "", gov.Length > 0 ? "GOVFOR  /  " + gov : "",
            op.Length > 0 ? "OPFOR  /  " + op : "", info.Govfor.ShipId, info.Opfor.ShipId);
        ShipName.Text = chart == null ? _ticker?.CurrentShipMapName :
            Loc.GetString("cmu-survey-sites", ("count", chart.Sites.Count));
        SurfaceMap.Disabled = chart == null;
        SurfaceMap.ToolTip = Loc.GetString(chart == null ? "cmu-survey-unavailable" : "cmu-survey-open");
        Orbit.ToolTip = Loc.GetString(chart == null ? "cmu-os-drag" : "cmu-survey-open") +
                        "\n" + Loc.GetString("cmu-orbit-training");
        PaintStaging();

        if (!_programs.TryGetValue(SurveyId, out var app))
            return;
        if (chart == null)
            FoldTool(SurveyId, true);
        else if (mapChanged)
            RefreshTool(SurveyId);
        else if (detailsChanged)
            app.Window.Body.Children.OfType<CmuSurveyPanel>().FirstOrDefault()?.RefreshSides();
    }

    private void PaintStaging()
    {
        var info = _survey.Info;
        GovPosition.Visible = info.Govfor.PlatoonId != null;
        OpPosition.Visible = info.Opfor.PlatoonId != null;
        Staging.Visible = GovPosition.Visible || OpPosition.Visible;
        if (!Staging.Visible)
            return;

        var width = Staging.Width / (GovPosition.Visible && OpPosition.Visible ? 2 : 1) - 18;
        var font = StyleNano.GetCrtFont(IoCManager.Resolve<IResourceCache>(), 8);
        void Badge(Button button, LobbyOrbitSide side, bool gov)
        {
            var faction = gov ? "GOVFOR" : "OPFOR";
            var call = faction + " / " + CmuSurveyModel.Unit(side);
            var location = _survey.Location(gov);
            button.ToolTip = faction + "  /  " + side.PlatoonName + "\n" + location;
            button.Disabled = _survey.Chart == null;
            button.Label.FontOverride = font;
            button.Label.FontColorOverride = gov ? Ink.Text : Ink.Caution;
            button.Text = LobbyCaption.Fit(width < 300 ? call : call + "    " + location, font, width, UIScale);
        }
        if (GovPosition.Visible)
            Badge(GovPosition, info.Govfor, true);
        if (OpPosition.Visible)
            Badge(OpPosition, info.Opfor, false);
    }

    private void OpenSurvey(bool? gov = null, CmuSurveySite? site = null)
    {
        if (_survey.Chart == null)
        {
            OsResponse.Text = Loc.GetString("cmu-survey-unavailable");
            return;
        }
        var approach = Orbit.VisibleInTree && Orbit.CanScan &&
            (!_programs.TryGetValue(SurveyId, out var old) || !old.Window.Visible);
        Orbit.SelectSurface(approach);
        OpenTool(SurveyId);
        if (!_programs.TryGetValue(SurveyId, out var app) ||
            app.Window.Body.Children.OfType<CmuSurveyPanel>().FirstOrDefault() is not { } panel)
            return;
        if (gov is { } side)
            panel.LocateSide(side);
        else if (site != null)
            panel.VisitLanding(site);
        if (approach)
            panel.Approach(Orbit);
    }

    private void TrackPin()
    {
        if (_survey.Level != 0 || _survey.OrbitPin is not { } pin)
            return;
        _artwork = false;
        _showOrbit = true;
        ApplyTerminal();
        Orbit.AimAt(pin);
        FoldTool(SurveyId, false);
    }

    private sealed class OrbitMarks : Control
    {
        private readonly CmuOrbitPlot _planet;
        private readonly CmuSurveyModel _data;
        private readonly Font _font = StyleNano.GetCrtChatFont(IoCManager.Resolve<IResourceCache>(), 10);

        public OrbitMarks(CmuOrbitPlot planet, CmuSurveyModel data)
        {
            _planet = planet;
            _data = data;
            MouseFilter = MouseFilterMode.Ignore;
        }

        public CmuSurveySite? LandingAt(Vector2 cursor)
        {
            CmuSurveySite? found = null;
            if (!_planet.ShowLocations || _data.Chart is not { } chart)
                return null;
            var closest = 11f * 11;
            foreach (var site in chart.Sites)
            {
                if (!site.Landing || !_planet.TryProject(site.Position, out var p))
                    continue;
                var distance = Vector2.DistanceSquared(cursor, p);
                if (distance >= closest)
                    continue;
                found = site;
                closest = distance;
            }
            return found;
        }

        protected override void Draw(DrawingHandleScreen h)
        {
            if (!_planet.ShowLocations || _data.Chart is not { } chart)
                return;
            var dot = Ink.TextBright;
            foreach (var site in chart.Sites)
            {
                if (site.Landing && _planet.TryProject(site.Position, out var projected))
                {
                    var p = projected * UIScale;
                    h.DrawCircle(p, 4 * UIScale, Ink.Void);
                    h.DrawCircle(p, 3 * UIScale, dot, false);
                }
            }
            DrawContact(h, _data.Base(true), "GOVFOR", Ink.Accent);
            DrawContact(h, _data.Base(false), "OPFOR", Ink.Alert);
            // Upper and lower decks share coordinates, but are never plotted as surface contacts.
            if (_data.Routing)
                DrawRoute(h);
            else
            {
                if (_data.OrbitPin is { } a && _data.OrbitEnd is { } b &&
                    _planet.TryProject(a, out var from) && _planet.TryProject(b, out var to))
                    h.DrawLine(from * UIScale, to * UIScale, Ink.Caution);
                DrawContact(h, _data.OrbitPin, "A", Ink.Caution, -1);
                DrawContact(h, _data.OrbitEnd, "B", Ink.Caution, 1);
            }
            if (!_planet.OnShip && _planet.Pointer is { } cursor && LandingAt(cursor) is { } target)
                DrawContact(h, target.Position, target.Name, Ink.TextBright, -1);
        }

        private void DrawRoute(DrawingHandleScreen h)
        {
            var route = _data.OrbitRoute;
            for (var i = 0; i < route.Count; i++)
            {
                if (i > 0)
                {
                    // Follow the chart over the sphere. Never draw a chord through the far side.
                    var start = route[i - 1];
                    var steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(start, route[i]) * 32));
                    var visible = _planet.TryProject(start, out var prev);
                    for (var j = 1; j <= steps; j++)
                    {
                        var uv = Vector2.Lerp(start, route[i], (float)j / steps);
                        var nextVisible = _planet.TryProject(uv, out var next);
                        if (visible && nextVisible)
                            h.DrawLine(prev * UIScale, next * UIScale, Ink.Caution);
                        prev = next;
                        visible = nextVisible;
                    }
                }
                if (!_planet.TryProject(route[i], out var point))
                    continue;
                h.DrawCircle(point * UIScale, 4 * UIScale, Ink.Void);
                h.DrawCircle(point * UIScale, 3 * UIScale, Ink.Caution, i == 0);
            }
            if (_data.OrbitWaypoint >= 0)
                DrawContact(h, _data.OrbitPin, $"{_data.OrbitWaypoint + 1:00} / {route.Count:00}", Ink.Caution, -1);
        }

        private void DrawContact(DrawingHandleScreen h, Vector2? uv, string text, Color ink, int lift = 0)
        {
            if (uv is not { } point || !_planet.TryProject(point, out var pos))
                return;
            var p = pos * UIScale;
            var r = 7 * UIScale;
            h.DrawCircle(p, r, Ink.Void);
            h.DrawCircle(p, r, ink, false);
            h.DrawCircle(p, r / 2, ink);
            var size = h.GetDimensions(_font, text, UIScale) + new Vector2(8, 4) * UIScale;
            var origin = p + new Vector2(p.X + size.X + r < PixelWidth ? r : -size.X - r,
                -size.Y / 2 + lift * size.Y);
            origin = Vector2.Clamp(origin, Vector2.Zero, Vector2.Max((Vector2)PixelSize - size, Vector2.Zero));
            if (lift != 0)
                h.DrawLine(p, origin + size / 2, ink);
            h.DrawRect(UIBox2.FromDimensions(origin, size), Ink.Void);
            h.DrawString(_font, origin + new Vector2(4, 2) * UIScale, text, UIScale, ink);
        }
    }
}

using System.Linq;
using System.Numerics;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Localization;

namespace Content.Client.CMU14.Lobby;

/// <summary>One local survey session. All levels share a camera, but never annotations.</summary>
internal sealed class CmuSurveyModel
{
    public const int MaxRoute = 24;

    private enum Tool { Pin, Ruler, Route }

    private sealed class Plan(string? texture, IReadOnlyList<CmuSurveySite> sites)
    {
        public readonly string? Texture = texture;
        public readonly IReadOnlyList<CmuSurveySite> Sites = sites;
        public Vector2? Pin;
        public Vector2? End;
        public string? SiteName;
        public CmuSurveySite? PinSite;
        public CmuSurveySite? EndSite;
        public readonly List<Vector2> Route = [];
        public readonly List<string> Names = [];
        public readonly List<CmuSurveySite?> Stops = [];
        public int Focus = -1;

        public string? FocusName => Focus >= 0 && Names[Focus].Length > 0 ? Names[Focus] : null;
        public CmuSurveySite? FocusSite => Focus < 0 ? null : Stops[Focus];

        public Vector2? Target(bool routing)
        {
            if (!routing)
                return Pin;
            return Focus < 0 ? null : Route[Focus];
        }
    }

    private readonly Dictionary<int, Plan> _plans = new() { [0] = new(null, []) };
    private Plan Current => _plans[Level];
    private Tool _tool;

    public CmuLobbySurveyPrototype? Chart { get; private set; }
    public LobbyOrbitInfo Info { get; private set; } = new();
    public string Title { get; private set; } = "";
    public int Level { get; private set; }
    public IReadOnlyList<int> AvailableLevels { get; private set; } = [0];
    public string? Texture => Current.Texture;
    public IReadOnlyList<CmuSurveySite> Sites => Current.Sites;
    public CmuSurveyKind? Filter { get; set; }
    public bool Visible(CmuSurveySite site) => Filter == null || site.Kind == Filter;
    public bool Grid = true;
    public bool Labels = true;
    public readonly CmuSurveyCamera Camera = new();

    public bool Measure
    {
        get => _tool == Tool.Ruler;
        set
        {
            if (value || Measure)
                _tool = value ? Tool.Ruler : Tool.Pin;
        }
    }

    public bool Routing
    {
        get => _tool == Tool.Route;
        set
        {
            if (value || Routing)
                _tool = value ? Tool.Route : Tool.Pin;
        }
    }

    public Vector2? Pin => Current.Target(Routing);
    public Vector2? End => Measure ? Current.End : null;
    public CmuSurveySite? Selected => _tool switch
    {
        Tool.Route => Current.FocusSite,
        Tool.Ruler when Current.End.HasValue => Current.EndSite,
        _ => Current.PinSite,
    };
    public string? SiteName => Routing ? Current.FocusName : Current.SiteName;

    public Vector2? OrbitPin => _plans[0].Target(Routing);
    public Vector2? OrbitEnd => Measure ? _plans[0].End : null;
    public int OrbitWaypoint => _plans[0].Focus;
    public IReadOnlyList<Vector2> OrbitRoute => _plans[0].Route;
    public IReadOnlyList<Vector2> Route => Current.Route;
    public IReadOnlyList<string> RouteNames => Current.Names;
    public int Waypoint => Current.Focus;
    public int RouteRevision { get; private set; }
    public bool AtLimit => Route.Count >= MaxRoute;
    public float RouteLeg => Route.Count < 2 ? 0 : Camera.Distance(Route[^2], Route[^1]);

    // A panel can be reopened after planning. Measure against the actual texture's
    // tile dimensions even when the view size, aspect ratio or zoom changed.
    public float RouteLength
    {
        get
        {
            var path = Current.Route;
            var total = 0f;
            for (var i = 1; i < path.Count; i++)
                total += Camera.Distance(path[i - 1], path[i]);
            return total;
        }
    }

    public void Update(LobbyOrbitInfo info, string title, CmuLobbySurveyPrototype? chart)
    {
        if (Info.MapId != info.MapId || Chart != chart)
        {
            _plans.Clear();
            _plans.Add(0, new Plan(chart?.Texture, chart?.Sites ?? []));
            if (chart != null)
            {
                foreach (var other in chart.Levels)
                    _plans.TryAdd(other.Z, new Plan(other.Texture, other.Sites));
            }
            AvailableLevels = _plans.Keys.Order().ToArray();
            Level = 0;
            Filter = null;
            _tool = Tool.Pin;
            Camera.Focus(new Vector2(0.5f), 1);
        }
        Info = info;
        Chart = chart;
        Title = title;
    }

    public bool SelectLevel(int z)
    {
        if (!_plans.ContainsKey(z))
            return false;
        if (Level != z)
        {
            Level = z;
            Filter = null;
        }
        return true;
    }

    public void Clear()
    {
        var plan = Current;
        if (Routing)
        {
            if (plan.Route.Count == 0)
                return;
            RouteRevision++;
            plan.Route.Clear();
            plan.Names.Clear();
            plan.Stops.Clear();
            plan.Focus = -1;
            return;
        }

        plan.Pin = plan.End = null;
        plan.SiteName = null;
        plan.PinSite = plan.EndSite = null;
    }

    public void Mark(Vector2 point, string? name = null) => Place(point, name, null);

    public void SelectSite(CmuSurveySite site) => Place(site.Position, site.Name, site);

    private void Place(Vector2 point, string? name, CmuSurveySite? site)
    {
        if (!CmuSurveyCamera.Inside(point))
            return;

        var plan = Current;
        if (Routing)
        {
            AddStop(plan, point, name, site);
            return;
        }

        if (Measure && plan.Pin.HasValue && !plan.End.HasValue)
        {
            plan.End = point;
            plan.EndSite = site;
            return;
        }
        plan.Pin = point;
        plan.PinSite = site;
        plan.SiteName = name;
        plan.End = null;
        plan.EndSite = null;
    }

    private void AddStop(Plan plan, Vector2 point, string? name, CmuSurveySite? site)
    {
        // Ignore a second click within half a tile of the last stop. Before a
        // texture is loaded the camera only knows normalized coordinates.
        if (plan.Route.Count > 0)
        {
            var last = plan.Route[^1];
            var nearby = Camera.Tiles == Vector2.One
                ? Vector2.DistanceSquared(last, point) <= 0.000001f
                : Camera.Distance(last, point) < 0.5f;
            if (nearby)
            {
                // A named mark or site on top of a freehand waypoint identifies that stop.
                if (string.IsNullOrEmpty(name))
                    return;
                plan.Focus = plan.Route.Count - 1;
                if (plan.Names[^1] == name && (site == null || plan.Stops[^1] == site && last == point))
                    return;
                plan.Route[^1] = point;
                plan.Names[^1] = name;
                plan.Stops[^1] = site;
                RouteRevision++;
                return;
            }
        }
        if (AtLimit)
            return;

        plan.Focus = plan.Route.Count;
        plan.Route.Add(point);
        plan.Names.Add(name ?? "");
        plan.Stops.Add(site);
        RouteRevision++;
    }

    /// <summary>Inspect an existing stop without changing the origin of the next leg.</summary>
    public void InspectWaypoint(int index)
    {
        if (index >= 0 && index < Current.Route.Count)
            Current.Focus = index;
    }

    public void Undo()
    {
        var plan = Current;
        var last = plan.Route.Count - 1;
        if (last < 0)
            return;
        plan.Route.RemoveAt(last);
        plan.Names.RemoveAt(last);
        plan.Stops.RemoveAt(last);
        plan.Focus = last - 1;
        RouteRevision++;
    }

    public Vector2? Base(bool gov)
    {
        var side = gov ? Info.Govfor : Info.Opfor;
        if (side.PlatoonId == null || side.InShip != false)
            return null;
        return gov ? Chart?.Govfor : Chart?.Opfor;
    }

    public static string Ship(LobbyOrbitSide side)
    {
        if (side.InShip != true || string.IsNullOrWhiteSpace(side.ShipName))
            return "";
        return side.ShipId == "USSBush" ? "USS Bush" : side.ShipName;
    }

    public static string Unit(LobbyOrbitSide side) => side.PlatoonId ?? "—";

    public string Location(bool gov)
    {
        var side = gov ? Info.Govfor : Info.Opfor;
        if (Base(gov) is { } at)
            return Loc.GetString("cmu-survey-ground") + "  " + CmuSurveyCamera.Sector(at);
        var ship = Ship(side);
        if (ship.Length > 0)
            return ship;
        return Loc.GetString(side.InShip switch
        {
            true => "cmu-survey-orbit",
            false => "cmu-survey-ground",
            _ => "cmu-survey-await",
        });
    }
}

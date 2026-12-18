using System.Linq;
using System.Numerics;
using Content.Shared.Administration.Logs;
using Content.Shared.Maps;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Client.Administration.UI.Logs;

/// <summary>Event-time tiles and entities rendered with the client world sprites.</summary>
internal sealed partial class CMUIncidentMap : Control
{
    private readonly int Side;
    private int Radius => Side / 2;
    private int Center => Side * Radius + Radius;
    private readonly List<CMUSceneSymbol>[] _objects;
    private Vector2? _pan;
    private int _zoom;
    private Vector2? _press;
    private Vector2 _dragCenter;
    private bool _dragging;
    internal event Action? Panned;
    internal event Action<Vector2>? PanReleased;
    internal event Action<Vector2>? PanApproachingEdge;
    internal bool Dragging => _press != null && _dragging;
    private bool _showSubfloor;
    internal bool ShowSubfloor
    {
        get => _showSubfloor;
        set
        {
            if (_showSubfloor == value)
                return;
            _showSubfloor = value;
            RefreshUtilities();
        }
    }
    private readonly Dictionary<string, (Texture? Texture, string Name)> _floors = new();
    private readonly Dictionary<int, CMUTileChange[]> _tileChanges = new();
    private CMULogPoint[] _points = [];
    private CMUIncidentScene? _scene;
    internal CMUIncidentScene? Scene => _scene;
    private string _summary = "";
    private int? _hover;
    private int? _pinned;
    public event Action<string>? Describe;

    public CMUIncidentMap() : this(CMUIncidentScene.Width) { }

    internal CMUIncidentMap(int side)
    {
        Side = side;
        _objects = new List<CMUSceneSymbol>[Side * Side];
        HorizontalExpand = true;
        RectClipContent = true;
        MouseFilter = MouseFilterMode.Stop;
        ToolTip = Loc.GetString("cmu-logs-examine");
        for (var i = 0; i < _objects.Length; i++)
            _objects[i] = new List<CMUSceneSymbol>();
    }

    public void SetEvent(SharedAdminLog log)
    {
        _points = log.Points ?? [];
        _inReplay = false;
        _camera = null;
        FollowingInFrame = false;
        _following = 0;
        _press = null;
        _pan = null;
        _cue = null;
        _scene = null;
        _hover = _pinned = null;
        _summary = "";
        ClearSprites();
        _floors.Clear();
        _tileChanges.Clear();
        foreach (var list in _objects)
            list.Clear();
        Visible = _points.Length > 0;
    }

    public void SetScene(CMUIncidentScene? scene, CMUIncidentMap? previous = null)
    {
        // A quick back-and-forth can produce two replies for the same immutable event.
        if (_points.Length == 0 || _scene != null)
            return;
        if (scene == null || scene.Tiles.Length != Side * Side)
        {
            _summary = Loc.GetString("cmu-logs-no-scene");
            Describe?.Invoke(_summary);
            return;
        }

        _scene = scene;
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        var localization = IoCManager.Resolve<ILocalizationManager>();
        var resources = IoCManager.Resolve<IResourceCache>();
        var floors = new HashSet<string>(scene.Floors);
        if (scene.TileChanges != null)
        {
            foreach (var group in scene.TileChanges.GroupBy(tile => tile.Cell))
                _tileChanges[group.Key] = group.ToArray();
            foreach (var tile in scene.TileChanges)
            {
                if (tile.Floor != null)
                    floors.Add(tile.Floor);
            }
        }
        foreach (var id in floors)
        {
            if (!prototypes.TryIndex<ContentTileDefinition>(id, out var def))
                continue;
            var name = localization.TryGetString(def.Name, out var translated) ? translated : def.Name;
            var texture = def.Sprite is { } path && resources.TryGetResource<TextureResource>(path, out var resource)
                ? resource.Texture
                : null;
            _floors[id] = (texture, name);
        }

        if (scene.Fixtures != null)
        {
            foreach (var timing in scene.Fixtures)
            {
                if (!timing.VisibleAt(0))
                    _hiddenFixtures.Add(timing.Index);
            }
        }
        BuildSprites(scene, prototypes, previous);
        for (var i = 0; i + 1 < scene.Objects.Length; i += 2)
        {
            var cell = scene.CellAt(i / 2);
            var symbol = scene.SymbolAt(i / 2);
            if (cell < _objects.Length && symbol < scene.Symbols.Length && !_hiddenFixtures.Contains(i / 2))
                _objects[cell].Add(scene.Symbols[symbol]);
        }
        foreach (var list in _objects)
            list.Sort(static (a, b) => a.Kind.CompareTo(b.Kind));

        _summary = ObjectList(_objects.SelectMany(cell => cell).OrderByDescending(obj => obj.Kind));
        _summary = _summary.Length == 0
            ? Loc.GetString("cmu-logs-no-objects")
            : Loc.GetString("cmu-logs-surroundings", ("list", _summary));
        if (scene.Truncated)
            _summary += " " + Loc.GetString("cmu-logs-truncated");
        Describe?.Invoke(DescribeCell(_pinned ?? _hover));
    }

    private static string ObjectList(IEnumerable<CMUSceneSymbol> objects)
    {
        return string.Join(" · ", objects.GroupBy(obj => obj).Select(group =>
        {
            var obj = group.Key;
            var name = obj.Kind switch
            {
                CMUSceneKind.Subfloor => Loc.GetString("cmu-logs-covered", ("name", obj.Name)),
                CMUSceneKind.Door => Loc.GetString("cmu-logs-closed-door", ("door", obj.Name)),
                CMUSceneKind.OpenDoor => Loc.GetString("cmu-logs-open-door", ("door", obj.Name)),
                _ => obj.Name,
            };
            return group.Count() == 1 ? name : $"{group.Count()}× {name}";
        }));
    }

    internal (string? Floor, byte Variant) TileAt(int cell)
    {
        if (_tileChanges.TryGetValue(cell, out var changes))
        {
            for (var i = changes.Length - 1; i >= 0; i--)
            {
                if (changes[i].Millis <= _millis)
                    return (changes[i].Floor, changes[i].Variant);
            }
        }
        if (_scene != null && _scene.Tiles[cell] is > 0 and var index && index <= _scene.Floors.Length)
            return (_scene.Floors[index - 1], _scene.Variants is { } v && cell < v.Length ? v[cell] : (byte) 0);
        return (null, 0);
    }

    private (Texture? Texture, string Name) Floor(int cell)
    {
        if (TileAt(cell).Floor is { } id)
            return _floors.GetValueOrDefault(id, (null, id));
        if (_inReplay && (_scene == null || _scene.Coverage is { } coverage && !coverage[cell]))
            return (null, Loc.GetString("cmu-logs-unrecorded"));
        return (null, Loc.GetString("cmu-logs-space"));
    }

    internal string DescribeCell(int? cell)
    {
        if (cell == null || _points.Length == 0)
            return _summary;
        var origin = _points[0];
        var index = cell.Value;
        var x = origin.X + index % Side - Radius;
        var y = origin.Y + index / Side - Radius;
        var floor = Floor(index).Name;
        var objects = ObjectList(_objects[index]);
        var names = _inReplay ? Array.Empty<string>() : _points.Where(p => p.Map == origin.Map && p.X == x && p.Y == y &&
            p.Name.Length != 0 && !_objects[index].Any(obj => obj.Name == p.Name)).Select(p => p.Name);
        var contents = string.Join(" · ", new[] { floor, objects }.Concat(names).Where(s => s.Length > 0));
        if (_inReplay)
        {
            foreach (var item in _groundItems)
            {
                if (item.Start <= _millis && _millis < item.End && item.X / 32 + item.Y / 32 * Side == index)
                    contents += " · " + item.Name;
            }
            foreach (var actor in _moving.Values)
            {
                if (actor.Position is not { } point || actor.HandIndex < 0 || actor.Track.Hands == null ||
                    (int) point.X + (int) (Side - point.Y) * Side != index)
                    continue;
                var held = actor.Track.Hands[actor.HandIndex].Items;
                if (held.Length == 0)
                    continue;
                var prototypes = IoCManager.Resolve<IPrototypeManager>();
                var items = string.Join(", ", held.Select(item =>
                {
                    var name = prototypes.TryIndex<EntityPrototype>(item.Prototype, out var proto) ? proto.Name : item.Prototype;
                    return item.Wielded ? Loc.GetString("cmu-logs-wielded", ("item", name)) : name;
                }));
                contents += " · " + Loc.GetString("cmu-logs-holding", ("name", actor.Track.Name), ("items", items));
            }
        }
        return Loc.GetString("cmu-logs-tile", ("x", x), ("y", y), ("contents", contents));
    }

    internal int ViewSize => _zoom == 0 ? (_following != 0 ? Math.Min(9, Side) : Math.Min(15, Side)) : _zoom;
    internal int ZoomSetting => _zoom;
    internal Vector2? Pan => _pan;
    internal void SetZoom(int tiles, Vector2? pan = null)
    {
        _zoom = tiles == 0 ? 0 : Math.Clamp(tiles, 3, Side);
        _pan = pan;
    }

    internal void Zoom(int direction, Vector2? at = null)
    {
        var before = at != null && TileSize > 0 ? (at.Value - Corner) / TileSize : ViewCenter;
        _zoom = Math.Clamp(ViewSize - 2 * direction, 3, Side);
        _pan = at != null && TileSize > 0
            ? before - (at.Value - new Vector2(PixelSize.X, PixelSize.Y) / 2) / TileSize : before;
        _pan = ViewCenter;
        if (_inReplay)
            SyncBubbles();
    }

    protected override void MouseWheel(GUIMouseWheelEventArgs args)
    {
        base.MouseWheel(args);
        if (args.Delta.Y == 0)
            return;
        Zoom(Math.Sign(args.Delta.Y), args.RelativePixelPosition);
        args.Handle();
    }

    private float TileSize => MathF.Floor(Math.Min(PixelSize.X, PixelSize.Y) / (float) ViewSize);
    internal Vector2 ViewCenter
    {
        get
        {
            var middle = new Vector2(Side / 2f);
            // On a pannable recording the loaded square is a buffer, not the edge of
            // the world. Keep the tile under the pointer even while crossing its edge.
            if (_camera == null && _pan is { } pan && PanReleased != null)
                return Vector2.Clamp(pan, middle - new Vector2(Side), middle + new Vector2(Side));
            return Vector2.Clamp(_camera ?? _pan ?? middle,
                new Vector2(ViewSize / 2f), new Vector2(Side - ViewSize / 2f));
        }
    }

    internal bool NeedsScenery(Vector2 shift)
    {
        var margin = Math.Max(0.5f, (Side - ViewSize) * 0.5f - 1);
        return Math.Abs(shift.X) >= margin || Math.Abs(shift.Y) >= margin;
    }
    private Vector2 Corner => new Vector2(PixelSize.X, PixelSize.Y) / 2f - ViewCenter * TileSize;

    private int? CellAt(Vector2 position)
    {
        if (TileSize < 1)
            return null;
        var offset = (position - Corner) / TileSize;
        if (offset.X < 0 || offset.X >= Side || offset.Y < 0 || offset.Y >= Side)
            return null;
        return (Side - 1 - (int) offset.Y) * Side + (int) offset.X;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        if (_press is { } press && TileSize >= 1 && (ViewSize < Side || PanReleased != null))
        {
            var delta = (Vector2) args.RelativePixelPosition - press;
            if (_dragging || delta.LengthSquared() > 16 * UIScale * UIScale)
            {
                if (!_dragging && _following != 0)
                {
                    _zoom = ViewSize;
                    _camera = null;
                    _following = 0;
                    FollowingInFrame = false;
                    Panned?.Invoke();
                }
                _dragging = true;
                PanTo(_dragCenter - delta / TileSize);
            }
        }
        var hover = CellAt(args.RelativePixelPosition);
        if (_hover == hover)
            return;
        _hover = hover;
        if (_pinned == null)
            Describe?.Invoke(DescribeCell(hover));
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _hover = null;
        Describe?.Invoke(DescribeCell(_pinned));
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (_inReplay && args.Function == EngineKeyFunctions.UIRightClick)
        {
            PickTrack(args.RelativePixelPosition);
            args.Handle();
            return;
        }
        if (args.Function != EngineKeyFunctions.UIClick)
            return;
        _press = args.RelativePixelPosition;
        _dragCenter = ViewCenter;
        _dragging = false;
        args.Handle();
    }

    internal void PanTo(Vector2 center)
    {
        _pan = center;
        _pan = ViewCenter;
        var shift = ViewCenter - new Vector2(Side * 0.5f);
        if (NeedsScenery(shift))
            PanApproachingEdge?.Invoke(shift);
        SyncBubbles();
    }

    protected override void ControlFocusExited()
    {
        base.ControlFocusExited();
        _press = null;
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function != EngineKeyFunctions.UIClick || _press is not { } press)
            return;
        _press = null;
        if (_dragging && TileSize >= 1)
        {
            var delta = (Vector2) args.RelativePixelPosition - press;
            PanTo(_dragCenter - delta / TileSize);
            var shift = ViewCenter - new Vector2(Side * 0.5f);
            if (NeedsScenery(shift))
                PanReleased?.Invoke(shift);
        }
        else
        {
            var cell = CellAt(args.RelativePixelPosition);
            _pinned = cell == _pinned ? null : cell;
            Describe?.Invoke(DescribeCell(_pinned ?? _hover));
        }
        args.Handle();
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        handle.DrawRect(PixelSizeBox, Color.FromHex("#0C121A"));
        var size = TileSize;
        if (_points.Length == 0 || size < 1)
            return;
        var corner = Corner;
        UIBox2 CellBox(int i) => UIBox2.FromDimensions(
            corner + new Vector2(i % Side, Side - 1 - i / Side) * size, new Vector2(size));

        for (var i = 0; i < _objects.Length; i++)
        {
            var box = CellBox(i);
            var (id, variant) = TileAt(i);
            if (id != null)
            {
                if (_floors.TryGetValue(id, out var tile) && tile.Texture is { } floor)
                {
                    var left = variant * 32 + 32 <= floor.Width ? variant * 32 : 0;
                    var source = UIBox2.FromDimensions(new Vector2(left, 0),
                        new Vector2(Math.Min(32, floor.Width), Math.Min(32, floor.Height)));
                    handle.DrawTextureRectRegion(floor, box, source);
                }
                else
                    handle.DrawRect(box, Color.FromHex("#374352"));
            }

            if (_inReplay && (_scene == null || _scene.Coverage is { } coverage && !coverage[i]))
            {
                handle.DrawRect(box, Color.FromHex("#202634"));
                handle.DrawLine(box.BottomLeft, box.TopRight, Color.FromHex("#323B4C"));
            }
            else if (_scene == null)
                handle.DrawRect(box, Color.FromHex("#536579").WithAlpha(0.25f), false);
        }
        DrawSprites(handle, corner, size);

        var origin = _points[0];
        foreach (var point in _inReplay ? Array.Empty<CMULogPoint>() : _points)
        {
            var x = point.X - origin.X;
            var y = point.Y - origin.Y;
            if (point.Map != origin.Map || x < -Radius || x > Radius || y < -Radius || y > Radius)
                continue;
            var box = CellBox(Center + x + y * Side);
            var tint = point.Player == null ? Color.FromHex("#F8BA63") : Color.FromHex("#6EDECE");
            if (_scene == null || _objects[Center + x + y * Side].Count == 0)
                handle.DrawCircle(box.Center, size * 0.09f, tint);
            if (x != 0 || y != 0)
                handle.DrawRect(box, tint, false);
        }

        if (_inReplay)
            DrawMotion(handle, corner, size);
        else
        {
            var focus = CellBox(Center);
            handle.DrawRect(UIBox2.FromDimensions(focus.TopLeft + new Vector2(1), new Vector2(size - 2)), Color.White, false);
        }
        if ((_pinned ?? _hover) is { } selected)
        {
            var tile = CellBox(selected);
            handle.DrawRect(tile, Color.Cyan.WithAlpha(0.22f));
            handle.DrawRect(tile, Color.Cyan, false);
        }
    }
}

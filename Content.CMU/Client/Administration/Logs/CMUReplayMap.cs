using System.Linq;
using System.Numerics;
using Content.Client.Resources;
using Content.Client.CMU14.Medical.Presentation.Visuals;
using Content.Shared.Administration.Logs;
using Content.Shared.Movement.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Client.Administration.UI.Logs;

internal sealed partial class CMUIncidentMap
{
    private sealed class Moving(CMUReplayTrack track, CMUSceneSymbol symbol, bool prone)
    {
        public readonly CMUReplayTrack Track = track;
        public readonly CMUSceneSymbol Symbol = symbol;
        public bool Prone = prone;
        public bool? Walking;
        public Vector2? Position;
        public int HandIndex = -1;
        public int BodyIndex = -1;
        public int PortraitIndex = -1;
        public int OutfitIndex = -1;
        public CMUSceneGear[] Worn = [];
        public byte Progress;
    }

    private readonly Dictionary<int, Moving> _moving = new();
    private Font? _nameFont;
    private readonly List<UIBox2> _badges = new();
    internal bool ShowNames = true;
    internal bool ShowSpeech = true;
    private CMUReplayCue[] _cues = [];
    internal event Action<int>? FocusTrack;
    private bool _inReplay;
    private int _following;
    private Vector2? _camera;
    private int _millis;
    private long _animationCenter;
    private CMUReplayCue? _cue;
    internal bool FollowingInFrame { get; private set; }

    internal bool HasMoreMotion(int direction) =>
        _moving.TryGetValue(_following, out var moving) && moving.Track.Samples is { Length: > 0 } samples &&
        (direction > 0 ? samples[^1].Millis > _millis : samples[0].Millis < _millis);

    internal bool FollowingAtEdge => FollowingInFrame && _camera is { } p && (p.X < 2 || p.Y < 2 || p.X >= Side - 2 || p.Y >= Side - 2);

    internal void StartMotion(CMUReplayTrack[] tracks, CMUReplayCue[]? cues = null, short? sceneAt = 0, long center = 0)
    {
        _inReplay = true;
        _animationCenter = center;
        _cues = cues ?? [];
        var entities = IoCManager.Resolve<IEntityManager>();
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        foreach (var recorded in tracks)
        {
            var track = recorded;
            var index = _drawOrder.FindIndex(p => p.Track == track.Key);
            CMUSceneSymbol symbol;
            var prone = false;
            CMUSceneGear[] worn = [];
            if (index >= 0 && _scene?.Actors != null &&
                Array.Find(_scene.Actors, a => a.Track == track.Key) is { } actor)
            {
                symbol = _scene.Symbols[_scene.SymbolAt(actor.ObjectIndex)];
                prone = actor.Prone;
                worn = actor.Gear.Where(part => part.Hand == null).ToArray();
                // The selected event has an exact sub-tile pose, even if it fell between two samples.
                var pos = actor.ObjectIndex * 3;
                if (sceneAt is { } time && _scene.Poses is { } poses && pos + 2 < poses.Length)
                {
                    var cell = _drawOrder[index].Cell;
                    var anchor = new CMUMotionSample(time, (short) (cell % Side * 32 + poses[pos]),
                        (short) (cell / Side * 32 + poses[pos + 1]), poses[pos + 2], prone);
                    var closest = Array.FindLastIndex(track.Samples, s => s.Millis <= time);
                    if (closest >= 0)
                        anchor = anchor with { Progress = track.Samples[closest].Progress };
                    track = track with
                    {
                        Samples = track.Samples.Where(sample => sample.Millis != time).Append(anchor)
                            .OrderBy(sample => sample.Millis).ToArray(),
                    };
                }
            }
            else
            {
                // The first seek applies the recorded appearance, even for actors
                // who entered the viewport long after the selected event.
                var id = track.Doll ?? track.Prototype;
                if (!prototypes.TryIndex<EntityPrototype>(id, out var proto) || !proto.Components.ContainsKey("Sprite"))
                    continue;
                var uid = entities.Spawn(id, MapCoordinates.Nullspace);
                _previews.Add(uid);
                if (!entities.TryGetComponent(uid, out SpriteComponent? sprite))
                    continue;
                entities.System<SpriteSystem>().ForceUpdate(uid);
                _drawOrder.Add(new PlacedSprite(uid, -1, Vector2.Zero, Angle.Zero, sprite.DrawDepth, track.Key));
                symbol = new CMUSceneSymbol(track.Prototype, track.Name, track.Vehicle ? CMUSceneKind.Vehicle : CMUSceneKind.Mob);
            }
            _moving[track.Key] = new Moving(track, symbol, prone) { Worn = worn };
        }
        foreach (var placed in _drawOrder)
            BindAnimations(entities, placed.Uid);
        _summary = Loc.GetString("cmu-logs-replay-examine");
        Describe?.Invoke(_summary);
    }

    // Do not draw a line through a teleport, off-screen interval, or a missed stretch of recording.
    internal static bool Sample(CMUMotionSample[] samples, int at, out Vector2 position, out CMUMotionSample pose,
        bool vehicle = false) => Sample(samples, at, out position, out pose, out _, vehicle);

    private static bool Sample(CMUMotionSample[] samples, int at, out Vector2 position, out CMUMotionSample pose,
        out bool walking, bool vehicle)
    {
        walking = false;
        position = default;
        pose = default;
        if (samples.Length == 0)
            return false;
        var i = 0;
        var endIndex = samples.Length;
        while (i + 1 < endIndex)
        {
            var mid = (i + endIndex) / 2;
            if (samples[mid].Millis <= at)
                i = mid;
            else
                endIndex = mid;
        }
        var a = samples[i];
        var b = i + 1 < samples.Length ? samples[i + 1] : a;
        var start = new Vector2(a.X, a.Y) / 32f;
        var end = new Vector2(b.X, b.Y) / 32f;
        var gap = b.Millis - a.Millis;
        pose = a;
        // Boosted vehicles can cover more than two tiles in a single sample interval.
        var distance = vehicle ? Math.Max(2f, gap * 0.015f) : 2f;
        if (at >= a.Millis && at < b.Millis && gap <= CMUIncidentReplay.MaxMotionGapMs && Vector2.DistanceSquared(start, end) <= distance * distance)
        {
            var fraction = (at - a.Millis) / (float) gap;
            walking = a.X != b.X || a.Y != b.Y;
            position = Vector2.Lerp(start, end, fraction);
            if (a.Progress > 0 && b.Progress >= a.Progress)
                pose = a with { Progress = (byte) Math.Round(a.Progress + (b.Progress - a.Progress) * fraction) };
            if (vehicle)
            {
                var turn = unchecked((sbyte) (b.Facing - a.Facing));
                pose = pose with { Facing = unchecked((byte) (a.Facing + (int) Math.Round(turn * fraction))) };
            }
            return true;
        }
        if (Math.Abs(at - a.Millis) > CMUIncidentReplay.SampleMs / 2)
            return false;
        position = start;
        return true;
    }

    internal void Seek(int at, CMUReplayCue? cue, int follow)
    {
        var previous = _millis;
        _millis = at;
        _busyFight = Actions == ActionDetail.Key && BusyFight(_cues, at);
        _cue = cue;
        // Keep the camera steady across a recording gap without keeping a phantom
        // actor on screen. Changing subjects or detaching releases the old viewpoint.
        if (_following != follow)
            _camera = null;
        _following = follow;
        FollowingInFrame = false;
        var changed = SeekFixtures(at);
        if ((_pinned ?? _hover) is { } inspected && _tileChanges.TryGetValue(inspected, out var tiles))
        {
            foreach (var tile in tiles)
                changed |= (previous < tile.Millis) != (at < tile.Millis);
        }
        var entities = IoCManager.Resolve<IEntityManager>();
        for (var i = 0; i < _drawOrder.Count; i++)
        {
            var entry = _drawOrder[i];
            if (entry.Track == 0 || !_moving.TryGetValue(entry.Track, out var moving))
                continue;
            var cell = -1;
            moving.Position = null;
            if (Sample(moving.Track.Samples, at, out var pos, out var pose, out var walking, moving.Track.Vehicle))
            {
                var layersChanged = moving.Walking != walking;
                if (layersChanged)
                {
                    moving.Walking = walking;
                    if (entities.TryGetComponent(entry.Uid, out SpriteMovementComponent? movement) &&
                        entities.TryGetComponent(entry.Uid, out SpriteComponent? sprite))
                    {
                        var system = entities.System<SpriteSystem>();
                        foreach (var (layer, data) in walking ? movement.MovementLayers : movement.NoMovementLayers)
                            system.LayerSetData((entry.Uid, sprite), layer, data);
                        system.ForceUpdate(entry.Uid);
                    }
                }
                cell = (int) pos.X + (int) pos.Y * Side;
                var point = new Vector2(pos.X, Side - pos.Y);
                moving.Position = point;
                moving.Progress = pose.Progress;
                var center = new Vector2((int) pos.X + 0.5f, Side - (int) pos.Y - 0.5f);
                var facing = new Angle(pose.Facing * (Math.Tau / 256));
                _drawOrder[i] = entry with { Cell = cell, Offset = point - center, Facing = facing };
                if (entry.Track == follow)
                {
                    _camera = point;
                    FollowingInFrame = true;
                }
                if (moving.Track.Portraits is { Length: > 0 } portraits)
                {
                    var portrait = Math.Max(0, Array.FindLastIndex(portraits, p => p.Millis <= at));
                    if (moving.PortraitIndex != portrait)
                    {
                        ApplyPortrait(entities, IoCManager.Resolve<IPrototypeManager>(), entry.Uid, portraits[portrait].Portrait);
                        entities.System<SpriteSystem>().ForceUpdate(entry.Uid);
                        moving.PortraitIndex = portrait;
                        layersChanged = true;
                    }
                }
                if (moving.Track.Worn is { Length: > 0 } outfits)
                {
                    var outfit = Math.Max(0, HandIndexAt(outfits, at));
                    if (outfit != moving.OutfitIndex)
                    {
                        ReplaceOutfit(entry.Uid, moving.Worn, outfits[outfit].Items);
                        moving.Worn = outfits[outfit].Items;
                        moving.OutfitIndex = outfit;
                        layersChanged = true;
                    }
                }
                if (moving.Track.Hands is { Length: > 0 } changes)
                {
                    var handIndex = HandIndexAt(changes, at);
                    if (handIndex != moving.HandIndex)
                    {
                        ReplaceHands(entry.Uid, handIndex < 0 ? [] : changes[handIndex].Items);
                        moving.HandIndex = handIndex;
                        layersChanged = true;
                        changed = true;
                    }
                }
                if (moving.Track.Bodies is { Length: > 0 } bodies)
                {
                    var bodyIndex = bodies.Length - 1;
                    while (bodyIndex > 0 && bodies[bodyIndex].Millis > at)
                        bodyIndex--;
                    if (moving.BodyIndex != bodyIndex)
                    {
                        var body = bodies[bodyIndex].Body;
                        if (body != null || moving.BodyIndex >= 0 || _scene?.Actors?.Any(a =>
                            a.Track == entry.Track && a.Body != null) == true)
                        {
                            IoCManager.Resolve<IEntityManager>().System<CMUMedicalOverlayVisualsSystem>()
                                .SetReplayBody(entry.Uid, body);
                        }
                        moving.BodyIndex = bodyIndex;
                        layersChanged = true;
                    }
                }
                // Gear changes can replace layers, including animated overlays.
                if (layersChanged)
                    BindAnimations(entities, entry.Uid);
                if (moving.Prone != pose.Prone)
                {
                    moving.Prone = pose.Prone;
                    IoCManager.Resolve<IEntityManager>().System<SpriteSystem>()
                        .SetRotation(entry.Uid, pose.Prone ? Angle.FromDegrees(90) : Angle.Zero);
                }
            }
            else
                _drawOrder[i] = entry with { Cell = -1 };
            if (entry.Cell == cell)
                continue;
            if (entry.Cell >= 0)
                _objects[entry.Cell].Remove(moving.Symbol);
            if (cell >= 0)
                _objects[cell].Add(moving.Symbol);
            changed = true;
        }
        if (_moving.Count != 0)
            SortSprites();
        SeekAnimations(entities.System<SpriteSystem>(), _animationCenter + at);
        SyncBubbles();
        if ((_pinned ?? _hover) is { } selected && (changed ||
            _groundItems.Any(item => (previous >= item.Start && previous < item.End) != (at >= item.Start && at < item.End))))
            Describe?.Invoke(DescribeCell(selected));
    }

    internal static int HandIndexAt(CMUHandChange[] changes, int at)
    {
        var index = changes.Length - 1;
        while (index >= 0 && changes[index].Millis > at)
            index--;
        return index;
    }

    private void PickTrack(Vector2 pixel)
    {
        var key = 0;
        if (CellAt(pixel) != null)
        {
            var point = (pixel - Corner) / TileSize;
            key = TrackAt(new(point.X, Side - point.Y));
        }
        FocusTrack?.Invoke(_following == key ? 0 : key);
    }

    // Use the recorded pose and the preview vehicle's collision shapes. Large vehicles
    // cover several tiles, and transparent pixels around a rotated hull are not seats.
    internal int TrackAt(Vector2 point)
    {
        var cell = (int) point.X + (int) point.Y * Side;
        var entities = IoCManager.Resolve<IEntityManager>();
        var fixtures = entities.System<FixtureSystem>();
        var vehicle = 0;
        for (var i = _drawOrder.Count - 1; i >= 0; i--)
        {
            var entry = _drawOrder[i];
            if (!_moving.TryGetValue(entry.Track, out var actor) || actor.Position is not { } pos)
                continue;
            if (entry.Cell == cell)
                return entry.Track;
            if (vehicle != 0 || !actor.Track.Vehicle || !entities.TryGetComponent(entry.Uid, out FixturesComponent? body))
                continue;
            var pose = new Robust.Shared.Physics.Transform(new Vector2(pos.X, Side - pos.Y), entry.Facing);
            foreach (var fixture in body.Fixtures.Values)
            {
                if (!fixture.Hard || !fixtures.TestPoint(fixture.Shape, pose, point))
                    continue;
                vehicle = entry.Track;
                break;
            }
        }
        return vehicle;
    }

    private void DrawNames(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        if (!ShowNames || _moving.Count == 0)
            return;
        _nameFont ??= IoCManager.Resolve<IResourceCache>().GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 10);
        foreach (var (key, actor) in _moving)
        {
            if (actor.Position is not { } position || _following != 0 && _following != key)
                continue;
            if (_busyFight && _following == 0 && key != _cue?.Actor && key != _cue?.TargetTrack &&
                _hover != (int) position.X + (int) (Side - position.Y) * Side)
                continue;
            var center = corner + position * size;
            if (center.X < 0 || center.Y < 0 || center.X >= PixelSize.X || center.Y >= PixelSize.Y)
                continue;
            var text = actor.Track.Name;
            var bounds = handle.GetDimensions(_nameFont, text, UIScale) + new Vector2(8, 4);
            if (bounds.X > PixelSize.X)
                continue;
            var left = Math.Clamp(center.X - bounds.X / 2, 0, PixelSize.X - bounds.X);
            var top = center.Y - size * 0.55f - bounds.Y;
            if (top < 0)
                top = center.Y + size * 0.55f;
            var box = UIBox2.FromDimensions(new Vector2(left, top), bounds);
            if (_badges.Any(existing => existing.Intersects(box)))
                continue;
            _badges.Add(box);
            handle.DrawRect(box, Color.Black.WithAlpha(0.78f));
            handle.DrawString(_nameFont, box.TopLeft + new Vector2(4, 2), text, UIScale,
                _following == key ? Color.Cyan : Color.White);
        }
    }

    private void DrawMotion(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        if (Actions != ActionDetail.Off && _cue is { } cue && _millis - cue.Millis is >= 0 and < 600 &&
            (Actions == ActionDetail.All || !CMULogGroups.Combat.Contains(cue.Type)))
        {
            foreach (var cell in cue.Cells)
            {
                var topLeft = corner + new Vector2(cell % Side, Side - 1 - cell / Side) * size;
                var box = UIBox2.FromDimensions(topLeft, new Vector2(size));
                handle.DrawRect(box, Color.Gold.WithAlpha(0.18f));
                handle.DrawRect(box, Color.Gold, false);
            }
        }
        _badges.Clear();
        _badges.AddRange(_speechBounds);
        DrawActions(handle, corner, size);
        DrawNames(handle, corner, size);
        if (!_moving.TryGetValue(_following, out var moving) || moving.Position is not { } point)
            return;
        handle.DrawCircle(corner + point * size, size * 0.55f, Color.Cyan, false);
        for (var i = 1; i < 6; i++)
        {
            if (!Sample(moving.Track.Samples, _millis - 200 * i, out var past, out _, moving.Track.Vehicle))
                break;
            var screen = new Vector2(past.X, Side - past.Y);
            if (Vector2.DistanceSquared(point, screen) > (moving.Track.Vehicle ? 9 : 4))
                break;
            handle.DrawCircle(corner + screen * size, size * 0.05f, Color.Cyan.WithAlpha(1f - i / 6f));
            point = screen;
        }
    }
}

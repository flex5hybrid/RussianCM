using System.Linq;
using System.Numerics;
using Content.Client.Resources;
using Content.Shared.Administration.Logs;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Client.Administration.UI.Logs;

internal sealed partial class CMUIncidentMap
{
    private sealed class Moving(CMUReplayTrack track, CMUSceneSymbol symbol, bool prone)
    {
        public readonly CMUReplayTrack Track = track;
        public readonly CMUSceneSymbol Symbol = symbol;
        public bool Prone = prone;
        public Vector2? Position;
    }

    private readonly Dictionary<int, Moving> _moving = new();
    private Font? _nameFont;
    private readonly List<UIBox2> _badges = new();
    internal bool ShowNames = true;
    internal event Action<int>? FocusTrack;
    private bool _inReplay;
    private int _following;
    private Vector2? _camera;
    private int _millis;
    private CMUReplayCue? _cue;
    internal bool FollowingInFrame => _camera != null;

    internal void StartMotion(CMUReplayTrack[] tracks)
    {
        _inReplay = true;
        var entities = IoCManager.Resolve<IEntityManager>();
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        foreach (var recorded in tracks)
        {
            var track = recorded;
            var index = _drawOrder.FindIndex(p => p.Track == track.Key);
            CMUSceneSymbol symbol;
            var prone = false;
            if (index >= 0 && _scene?.Actors != null &&
                Array.Find(_scene.Actors, a => a.Track == track.Key) is { } actor)
            {
                symbol = _scene.Symbols[_scene.Objects[actor.ObjectIndex * 2 + 1]];
                prone = actor.Prone;
                // The selected event has an exact sub-tile pose, even if it fell between two samples.
                var pos = actor.ObjectIndex * 3;
                if (_scene.Poses is { } poses && pos + 2 < poses.Length)
                {
                    var cell = _drawOrder[index].Cell;
                    var anchor = new CMUMotionSample(0, (short) (cell % Side * 32 + poses[pos]),
                        (short) (cell / Side * 32 + poses[pos + 1]), poses[pos + 2], prone);
                    track = track with
                    {
                        Samples = track.Samples.Where(sample => sample.Millis != 0).Append(anchor)
                            .OrderBy(sample => sample.Millis).ToArray(),
                    };
                }
            }
            else
            {
                // Someone moved through the frame but was not present at the incident. Only their base
                // appearance was sampled. Never resolve an entity in the live world to fill in missing data.
                var id = track.Doll ?? track.Prototype;
                if (!prototypes.TryIndex<EntityPrototype>(id, out var proto) || !proto.Components.ContainsKey("Sprite"))
                    continue;
                var uid = entities.Spawn(id, MapCoordinates.Nullspace);
                _previews.Add(uid);
                if (!entities.TryGetComponent(uid, out SpriteComponent? sprite))
                    continue;
                entities.System<SpriteSystem>().ForceUpdate(uid);
                _drawOrder.Add(new PlacedSprite(uid, -1, Vector2.Zero, Angle.Zero, sprite.DrawDepth, track.Key));
                symbol = new CMUSceneSymbol(track.Prototype, track.Name, CMUSceneKind.Mob);
            }
            _moving[track.Key] = new Moving(track, symbol, prone);
        }
        _summary = Loc.GetString("cmu-logs-replay-examine");
        Describe?.Invoke(_summary);
    }

    // Do not draw a line through a teleport, off-screen interval, or a missed stretch of recording.
    internal static bool Sample(CMUMotionSample[] samples, int at, out Vector2 position, out CMUMotionSample pose)
    {
        position = default;
        pose = default;
        if (samples.Length == 0)
            return false;
        var i = 0;
        while (i + 1 < samples.Length && samples[i + 1].Millis <= at)
            i++;
        var a = samples[i];
        var b = i + 1 < samples.Length ? samples[i + 1] : a;
        var start = new Vector2(a.X, a.Y) / 32f;
        var end = new Vector2(b.X, b.Y) / 32f;
        var gap = b.Millis - a.Millis;
        pose = a;
        if (at >= a.Millis && at < b.Millis && gap <= 350 && Vector2.DistanceSquared(start, end) <= 4)
        {
            position = Vector2.Lerp(start, end, (at - a.Millis) / (float) gap);
            return true;
        }
        if (Math.Abs(at - a.Millis) > CMUIncidentReplay.SampleMs / 2)
            return false;
        position = start;
        return true;
    }

    internal void Seek(int at, CMUReplayCue? cue, int follow)
    {
        _millis = at;
        _cue = cue;
        _following = follow;
        _camera = null;
        var changed = false;
        for (var i = 0; i < _drawOrder.Count; i++)
        {
            var entry = _drawOrder[i];
            if (entry.Track == 0 || !_moving.TryGetValue(entry.Track, out var moving))
                continue;
            var cell = -1;
            moving.Position = null;
            if (Sample(moving.Track.Samples, at, out var pos, out var pose))
            {
                cell = (int) pos.X + (int) pos.Y * Side;
                var point = new Vector2(pos.X, Side - pos.Y);
                moving.Position = point;
                var center = new Vector2((int) pos.X + 0.5f, Side - (int) pos.Y - 0.5f);
                var facing = new Angle(pose.Facing * (Math.Tau / 256));
                _drawOrder[i] = entry with { Cell = cell, Offset = point - center, Facing = facing };
                if (entry.Track == follow)
                    _camera = Vector2.Clamp(point, new Vector2(2.5f), new Vector2(Side - 2.5f));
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
        if (changed && (_pinned ?? _hover) is { } selected)
            Describe?.Invoke(DescribeCell(selected));
    }

    private void PickTrack(int? cell)
    {
        foreach (var entry in _drawOrder)
        {
            if (entry.Cell == cell && _moving.ContainsKey(entry.Track))
            {
                FocusTrack?.Invoke(_following == entry.Track ? 0 : entry.Track);
                return;
            }
        }
        FocusTrack?.Invoke(0);
    }

    private void DrawNames(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        if (!ShowNames || _moving.Count == 0)
            return;
        _nameFont ??= IoCManager.Resolve<IResourceCache>().GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 10);
        _badges.Clear();
        foreach (var (key, actor) in _moving)
        {
            if (actor.Position is not { } position || _following != 0 && _following != key)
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
        if (_cue is { } cue && Math.Abs(_millis - cue.Millis) < 600)
        {
            foreach (var cell in cue.Cells)
            {
                var topLeft = corner + new Vector2(cell % Side, Side - 1 - cell / Side) * size;
                var box = UIBox2.FromDimensions(topLeft, new Vector2(size));
                handle.DrawRect(box, Color.Gold.WithAlpha(0.18f));
                handle.DrawRect(box, Color.Gold, false);
            }
        }
        DrawNames(handle, corner, size);
        if (!_moving.TryGetValue(_following, out var moving) || moving.Position is not { } point)
            return;
        handle.DrawCircle(corner + point * size, size * 0.55f, Color.Cyan, false);
        for (var i = 1; i < 6; i++)
        {
            if (!Sample(moving.Track.Samples, _millis - 200 * i, out var past, out _))
                break;
            var screen = new Vector2(past.X, Side - past.Y);
            if (Vector2.DistanceSquared(point, screen) > 4)
                break;
            handle.DrawCircle(corner + screen * size, size * 0.05f, Color.Cyan.WithAlpha(1f - i / 6f));
            point = screen;
        }
    }
}

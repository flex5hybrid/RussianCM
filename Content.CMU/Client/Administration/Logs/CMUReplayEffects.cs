using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Client.Resources;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Client.Administration.UI.Logs;

internal sealed partial class CMUIncidentMap
{
    private CMUFlight[] _flights = [];
    private readonly Dictionary<string, Texture> _shots = new();
    private Font? _bubbleFont;
    internal bool ShowActions = true;

    internal void SetFlights(CMUFlight[]? flights)
    {
        _flights = flights ?? [];
        _shots.Clear();
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        var sprites = IoCManager.Resolve<IEntityManager>().System<SpriteSystem>();
        foreach (var path in _flights)
        {
            if (!_shots.ContainsKey(path.Prototype) && prototypes.TryIndex<EntityPrototype>(path.Prototype, out var proto) &&
                proto.Components.ContainsKey("Sprite"))
                _shots.Add(path.Prototype, sprites.GetPrototypeIcon(proto).Default);
        }
    }

    private Vector2 CellCenter(int cell) => new(cell % Side + 0.5f, Side - 0.5f - cell / Side);

    private void DrawActions(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        if (ShowActions)
        {
            DrawFlights(handle, corner, size);
            foreach (var actor in _moving.Values)
            {
                if (actor.Position is not { } p || actor.Progress == 0)
                    continue;
                var start = corner + (p + new Vector2(-0.46f, 0.49f)) * size;
                var width = size * 0.92f;
                handle.DrawRect(UIBox2.FromDimensions(start, new Vector2(width, 6 * UIScale)), Color.Black);
                handle.DrawRect(UIBox2.FromDimensions(start + new Vector2(1, 1),
                    new Vector2(Math.Max(0, width - 2) * (actor.Progress - 1) / 100f, 6 * UIScale - 2)), Color.LightGreen);
            }
        }
        for (var i = _cues.Length - 1; i >= 0; i--)
        {
            var cue = _cues[i];
            var age = _millis - cue.Millis;
            if (age < 0 || cue.Cells.Length == 0)
                continue;
            if (age > 1150)
                break;
            var source = cue.From is { } from ? new Vector2(from.X, Side - from.Y) : CellCenter(cue.Source ?? cue.Cells[0]);
            var actor = _moving.GetValueOrDefault(cue.Actor);
            var point = corner + (actor?.Position ?? source) * size;
            if (!ShowActions)
                break;

            var target = corner + (cue.To is { } to ? new Vector2(to.X, Side - to.Y) : CellCenter(cue.Target ?? cue.Cells[0])) * size;
            var start = corner + source * size;
            if (age <= 260 && cue.Source != null && cue.Type is LogType.RMCGunShot or LogType.HitScanHit or LogType.MeleeHit)
            {
                var tint = cue.Type == LogType.MeleeHit ? Color.Orange : Color.Gold;
                if (cue.Target != null && Vector2.DistanceSquared(start, target) > 1)
                {
                    // A gun log gives an aim direction, not a hit. Use a short muzzle flash only.
                    var end = cue.Type == LogType.RMCGunShot
                        ? start + Vector2.Normalize(target - start) * size * 0.6f : target;
                    handle.DrawLine(start, end, tint);
                    handle.DrawCircle(end, size * 0.09f, tint);
                }
                handle.DrawCircle(start, size * 0.23f, tint, false);
            }
            if (cue.Type is LogType.BulletHit or LogType.HitScanHit or LogType.ExplosionHit ||
                cue.Type == LogType.MeleeHit && cue.Target != null)
            {
                if (age < 360)
                {
                    var span = new Vector2(size * 0.14f);
                    handle.DrawLine(target - span, target + span, Color.OrangeRed);
                    span.X *= -1;
                    handle.DrawLine(target - span, target + span, Color.OrangeRed);
                }
            }
            if (age <= 450 && cue.Source != null && cue.Target != null &&
                cue.Type is LogType.InteractUsing or LogType.ForceFeed or LogType.InteractHand)
            {
                var tint = Color.LightBlue.WithAlpha(1 - age / 500f);
                handle.DrawLine(start, target, tint);
                handle.DrawCircle(target, size * 0.22f, tint, false);
            }
            if (cue.Damage is { } damage && damage >= 0)
            {
                if (_moving.GetValueOrDefault(cue.TargetTrack)?.Position is { } injured)
                    target = corner + injured * size;
                var amount = damage > 0 ? "−" + damage.ToString("0.##", CultureInfo.InvariantCulture)
                    : Loc.GetString("cmu-logs-blocked");
                Badge(handle, target - new Vector2(0, age * 0.00045f * size), size, amount,
                    damage > 0 ? Color.FromHex("#FFA095") : Color.LightGray);
            }
            else if (cue.Type is LogType.Pickup or LogType.Drop or LogType.Throw or LogType.InteractUsing or
                     LogType.ForceFeed or LogType.Trigger or LogType.RMCGunShot or LogType.RMCExecution)
            {
                var action = CustomControls.AdminLogLabel.DisplayType(cue.Type.ToString());
                Badge(handle, point, size, string.IsNullOrEmpty(cue.Tool) ? action : $"{action} · {cue.Tool}",
                    Color.FromHex("#FFE1A0"));
            }
        }
    }

    private void DrawFlights(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        Vector2 Position(CMUFlightSample p) => corner + new Vector2(p.X / 32f, Side - p.Y / 32f) * size;
        foreach (var flight in _flights)
        {
            var samples = flight.Samples;
            if (samples.Length == 0 || _millis < samples[0].Millis || _millis > samples[^1].Millis + 130)
                continue;
            var i = samples.Length - 1;
            while (i > 0 && samples[i].Millis > _millis)
                i--;
            var point = Position(samples[i]);
            if (i + 1 < samples.Length && samples[i + 1].Millis - samples[i].Millis is > 0 and <= 120 &&
                Vector2.DistanceSquared(point, Position(samples[i + 1])) <= 16 * size * size)
            {
                var a = samples[i];
                var b = samples[i + 1];
                point = Vector2.Lerp(point, Position(b), (_millis - a.Millis) / (float) (b.Millis - a.Millis));
            }
            else if (_millis > samples[i].Millis + 130)
                continue;

            var tail = point;
            for (var j = i; j >= 0 && _millis - samples[j].Millis <= 130; j--)
            {
                var prev = Position(samples[j]);
                if (Vector2.DistanceSquared(tail, prev) > 16 * size * size)
                    break;
                handle.DrawLine(prev, tail, Color.Gold.WithAlpha(0.8f));
                tail = prev;
            }
            if (_shots.TryGetValue(flight.Prototype, out var icon))
                handle.DrawTextureRect(icon, UIBox2.FromDimensions(point - new Vector2(size / 2), new Vector2(size)));
            else
                handle.DrawCircle(point, size * 0.06f, Color.Gold);
        }
    }

    private void Badge(DrawingHandleScreen handle, Vector2 point, float size, string text, Color color)
    {
        if (point.X < 0 || point.X >= PixelSize.X || point.Y < 0 || point.Y >= PixelSize.Y || _badges.Count >= 14)
            return;
        _bubbleFont ??= IoCManager.Resolve<IResourceCache>().GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11);
        var max = Math.Min(245 * UIScale, PixelSize.X - 14);
        if (max < 30)
            return;
        text = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (text.Length == 0)
            return;
        var len = Math.Min(text.Length, 60);
        while (len > 1 && handle.GetDimensions(_bubbleFont, text.AsSpan(0, len), UIScale).X > max - 12)
            len--;
        if (char.IsHighSurrogate(text[len - 1]))
            len--;
        var line = len == text.Length ? text : text[..len] + "…";
        var bounds = handle.GetDimensions(_bubbleFont, line, UIScale) + new Vector2(12, 6);
        var left = Math.Clamp(point.X - bounds.X / 2, 0, Math.Max(0, PixelSize.X - bounds.X));
        var y = point.Y - 0.65f * size - bounds.Y;
        for (var i = 0; i < 4; i++)
        {
            if (i == 2)
                y = point.Y + 0.65f * size;
            var box = UIBox2.FromDimensions(new Vector2(left, y), bounds);
            if (y >= 0 && y + bounds.Y <= PixelSize.Y && !_badges.Any(b => b.Intersects(box)))
            {
                _badges.Add(box);
                handle.DrawRect(box, Color.FromHex("#101925").WithAlpha(0.96f));
                handle.DrawRect(box, color.WithAlpha(0.75f), false);
                handle.DrawString(_bubbleFont, box.TopLeft + new Vector2(6, 3), line, UIScale, color);
                return;
            }
            y += (i < 2 ? -1 : 1) * (bounds.Y + 2);
        }
    }
}

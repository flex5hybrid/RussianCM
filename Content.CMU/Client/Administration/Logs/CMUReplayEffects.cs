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
using Robust.Shared.Map;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Prototypes;

namespace Content.Client.Administration.UI.Logs;

internal sealed partial class CMUIncidentMap
{
    private CMUFlight[] _flights = [];
    private CMUMuzzleFlash[]? _flashes;
    private sealed record FlashArt(RSI.State State, Vector2 Offset, Vector2 Scale, int Depth);
    private readonly Dictionary<string, FlashArt> _flashArt = new();
    private readonly Dictionary<string, IRsiStateLike> _shots = new();
    private Font? _bubbleFont;
    internal enum ActionDetail : byte { Key, All, Off }
    internal ActionDetail Actions = ActionDetail.Key;
    private readonly Dictionary<int, (CMUReplayCue Cue, float Total, int Hits)> _damageGroups = new();
    private readonly HashSet<int> _actionOwners = new();
    private readonly List<CMUReplayCue> _important = new();
    private bool _busyFight;

    internal static bool BusyFight(CMUReplayCue[] cues, int at)
    {
        var count = 0;
        for (var i = cues.Length - 1; i >= 0; i--)
        {
            var age = at - cues[i].Millis;
            if (age > 1000)
                break;
            if (age >= 0 && CMULogGroups.Combat.Contains(cues[i].Type) && ++count >= 4)
                return true;
        }
        return false;
    }

    // Rebuild from the cursor, so scrubbing back through a burst gives the same result.
    internal static void SelectActions(CMUReplayCue[] cues, int at, int focus,
        Dictionary<int, (CMUReplayCue Cue, float Total, int Hits)> groups,
        HashSet<int> owners, List<CMUReplayCue> important)
    {
        groups.Clear();
        owners.Clear();
        important.Clear();
        for (var i = cues.Length - 1; i >= 0; i--)
        {
            var cue = cues[i];
            var age = at - cue.Millis;
            if (age < 0 || cue.Cells.Length == 0)
                continue;
            if (age > 850)
                break;
            if (cue.Damage is { } damage && damage >= 0)
            {
                // Never merge two unidentified victims just because they share a tile.
                var victim = cue.TargetTrack > 0 ? cue.TargetTrack : -i - 1;
                if (groups.TryGetValue(victim, out var previous))
                    groups[victim] = (previous.Cue, previous.Total + damage, previous.Hits + 1);
                else
                    groups.Add(victim, (cue, damage, 1));
            }
            else if (cue.Type is LogType.Pickup or LogType.Drop or LogType.Throw or LogType.InteractUsing or
                     LogType.ForceFeed or LogType.RMCExecution)
            {
                if (owners.Add(cue.Actor))
                    important.Add(cue);
            }
        }
        foreach (var group in groups.Values)
            important.Add(group.Cue);
        int Rank(CMUReplayCue cue)
        {
            var focused = focus > 0 && (cue.Actor == focus || cue.TargetTrack == focus);
            var rank = cue.Type is LogType.RMCExecution or LogType.ForceFeed ? 0 : cue.Damage != null ? 1 : 2;
            return rank + (focused ? 0 : 3);
        }
        important.Sort((a, b) =>
        {
            var byRole = Rank(a).CompareTo(Rank(b));
            return byRole != 0 ? byRole : b.Millis.CompareTo(a.Millis);
        });
    }

    internal void SetFlashes(CMUMuzzleFlash[]? flashes)
    {
        _flashes = flashes;
        _flashArt.Clear();
        if (flashes == null)
            return;
        var entities = IoCManager.Resolve<IEntityManager>();
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        foreach (var flash in flashes)
        {
            if (_flashArt.ContainsKey(flash.Prototype) || !prototypes.HasIndex<EntityPrototype>(flash.Prototype))
                continue;
            // Keep the real effect's sprite and timing, but no live despawn timer.
            var uid = entities.Spawn(flash.Prototype, MapCoordinates.Nullspace);
            try
            {
                if (!entities.TryGetComponent(uid, out SpriteComponent? sprite))
                    continue;
                entities.System<SpriteSystem>().ForceUpdate(uid);
                foreach (var layer in sprite.LayerData)
                {
                    if (!layer.Visible || layer.ActualState is not { } state)
                        continue;
                    _flashArt.Add(flash.Prototype, new(state, sprite.Offset, sprite.Scale * layer.Scale, sprite.DrawDepth));
                    break;
                }
            }
            finally
            {
                entities.DeleteEntity(uid);
            }
        }
    }

    internal int FlashFrame(string prototype, int age)
    {
        if (age < 0 || age >= 400 || !_flashArt.TryGetValue(prototype, out var art))
            return -1;
        return EffectFrame(art.State, age, false);
    }

    // Projectile sprites loop in flight. A flash plays its animation once.
    private static int EffectFrame(IRsiStateLike state, int age, bool loop)
    {
        if (!state.IsAnimated)
            return 0;
        var seconds = age / 1000f;
        if (loop)
        {
            var duration = 0f;
            for (var i = 0; i < state.AnimationFrameCount; i++)
                duration += state.GetDelay(i);
            if (duration <= 0)
                return 0;
            seconds %= duration;
        }
        for (var i = 0; i < state.AnimationFrameCount; i++)
        {
            if (seconds < state.GetDelay(i))
                return i;
            seconds -= state.GetDelay(i);
        }
        return loop ? 0 : -1;
    }

    private void DrawFlashes(DrawingHandleScreen handle, Vector2 corner, float size, int after, int before)
    {
        if (_flashes == null || Actions == ActionDetail.Off)
            return;
        foreach (var flash in _flashes)
        {
            var age = _millis - flash.Millis;
            if (age < 0 || age >= 400 || !_flashArt.TryGetValue(flash.Prototype, out var art) ||
                art.Depth <= after || art.Depth > before)
                continue;
            var frame = FlashFrame(flash.Prototype, age);
            if (frame < 0)
                continue;
            var center = new Vector2(flash.Position.X, Side - flash.Position.Y);
            if (_moving.TryGetValue(flash.Shooter, out var shooter) && shooter.Position is { } actor &&
                Vector2.DistanceSquared(actor, center) < 4)
                center = actor;
            var point = corner + (center + new Vector2(flash.Offset.X, -flash.Offset.Y)) * size;
            var texture = art.State.GetFrame(RsiDirection.South, frame);
            var dims = new Vector2(texture.Width, texture.Height) * art.Scale * (size / EyeManager.PixelsPerMeter);
            var pivot = point + new Vector2(art.Offset.X, -art.Offset.Y) * size;
            var transform = handle.GetTransform();
            handle.SetTransform(Matrix3x2.CreateRotation(-flash.Rotation, point) * transform);
            handle.DrawTextureRect(texture, UIBox2.FromDimensions(pivot - dims * 0.5f, dims));
            handle.SetTransform(transform);
        }
    }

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
                _shots.Add(path.Prototype, sprites.GetPrototypeIcon(proto));
        }
    }

    private Vector2 CellCenter(int cell) => new(cell % Side + 0.5f, Side - 0.5f - cell / Side);

    private void DrawActions(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        if (Actions == ActionDetail.Off)
            return;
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
        for (var i = _cues.Length - 1; i >= 0; i--)
        {
            var cue = _cues[i];
            var age = _millis - cue.Millis;
            if (age < 0 || cue.Cells.Length == 0)
                continue;
            if (age > 1150)
                break;
            var source = cue.From is { } from ? new Vector2(from.X, Side - from.Y) : CellCenter(cue.Source ?? cue.Cells[0]);
            var point = corner + (_moving.GetValueOrDefault(cue.Actor)?.Position ?? source) * size;

            var target = corner + (cue.To is { } to ? new Vector2(to.X, Side - to.Y) : CellCenter(cue.Target ?? cue.Cells[0])) * size;
            var start = corner + source * size;
            if (age <= 260 && cue.Source != null && (cue.Type is LogType.HitScanHit or LogType.MeleeHit ||
                cue.Type == LogType.RMCGunShot && _flashes == null))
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
            if (Actions == ActionDetail.Key)
                continue;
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
        if (Actions != ActionDetail.Key)
            return;
        SelectActions(_cues, _millis, _following, _damageGroups, _actionOwners, _important);
        var limit = Math.Clamp((int) (PixelSize.X / (185 * UIScale)), 2, 5);
        var first = _badges.Count;
        foreach (var cue in _important)
        {
            if (_badges.Count - first >= limit)
                break;
            if (cue.Damage is { } damage)
            {
                var hits = 1;
                if (cue.TargetTrack > 0 && _damageGroups.TryGetValue(cue.TargetTrack, out var group))
                    (damage, hits) = (group.Total, group.Hits);
                var position = _moving.GetValueOrDefault(cue.TargetTrack)?.Position ??
                    (cue.To is { } to ? new Vector2(to.X, Side - to.Y) : CellCenter(cue.Target ?? cue.Cells[0]));
                var label = damage > 0 ? "−" + damage.ToString("0.##", CultureInfo.InvariantCulture)
                    : Loc.GetString("cmu-logs-blocked");
                if (hits > 1)
                    label += $"  ({hits})";
                Badge(handle, corner + position * size, size, label, Color.FromHex("#FFA095"));
            }
            else
            {
                var position = _moving.GetValueOrDefault(cue.Actor)?.Position ?? CellCenter(cue.Source ?? cue.Cells[0]);
                Badge(handle, corner + position * size, size, CustomControls.AdminLogLabel.DisplayType(cue.Type.ToString()),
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

            var age = _millis - samples[i].Millis;
            var tail = point;
            for (var j = i; Actions == ActionDetail.All && j >= 0 && _millis - samples[j].Millis <= 130; j--)
            {
                var prev = Position(samples[j]);
                if (Vector2.DistanceSquared(tail, prev) > 16 * size * size)
                    break;
                handle.DrawLine(prev, tail, Color.Gold.WithAlpha(0.7f * (1 - (_millis - samples[j].Millis) / 130f)));
                tail = prev;
            }
            // A short exposure keeps same-tick shots visible without parking bullets
            // on the target for the full lifetime of the optional trail.
            var alpha = i + 1 < samples.Length ? 1f : Math.Max(0f, 1f - age / 55f);
            if (alpha <= 0)
                continue;
            if (_shots.TryGetValue(flight.Prototype, out var state))
            {
                var icon = state.GetFrame(RsiDirection.South, EffectFrame(state, _millis - samples[0].Millis, true));
                var dimensions = new Vector2(icon.Width, icon.Height) * (size / EyeManager.PixelsPerMeter);
                var original = handle.GetTransform();
                handle.SetTransform(Matrix3x2.CreateRotation(-samples[i].Facing * MathF.Tau / 256f, point) * original);
                handle.DrawTextureRect(icon, UIBox2.FromDimensions(point - dimensions / 2, dimensions), Color.White.WithAlpha(alpha));
                handle.SetTransform(original);
            }
            else
                handle.DrawCircle(point, size * 0.06f, Color.Gold.WithAlpha(alpha));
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

using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;

namespace Content.Server.Administration.Logs;

// The interpolated log keeps its original wording. The speaker's actual line and style
// are recorded separately so playback never has to guess the text of an emote.
internal readonly record struct CMULogSpeech(string Log, string? Shown, string? Style = null, string? LanguageIcon = null,
    string? Channel = null, string? Accent = null)
{
    public override string ToString() => Log;
}

public sealed partial class AdminLogManager
{
    // The page cache retains positions only. Keep a bounded window for logs awaiting a DB flush.
    private readonly Dictionary<(int Round, int Id), CMUIncidentScene> _recentScenes = new();
    private readonly Queue<(int Round, int Id)> _sceneOrder = new();

    private void CMUCacheScene(int round, int id, CMUIncidentScene scene)
    {
        var key = (round, id);
        _recentScenes[key] = scene;
        _sceneOrder.Enqueue(key);
        if (_sceneOrder.Count > 4096)
            _recentScenes.Remove(_sceneOrder.Dequeue());
    }

    internal async Task<CMUIncidentScene?> CMUGetScene(int round, int id, CancellationToken token)
    {
        if (_recentScenes.TryGetValue((round, id), out var cached))
            return cached;

        var query = new LogFilter { Round = round, CMUExactId = id, Limit = 1, CancellationToken = token };
        await foreach (var record in AllJson(query).WithCancellation(token))
        {
            using (record)
            {
                if (record.RootElement.TryGetProperty("cmuScene", out var value))
                    return value.Deserialize<CMUIncidentScene>(JsonSerializerOptions.Web);
            }
        }
        return null;
    }

    internal EntityUid? CMULastCombatant { get; private set; }

    private static bool CMUCombatDamage(LogType type)
        => type is LogType.Damaged or LogType.ExplosionHit or LogType.BulletHit or LogType.HitScanHit or LogType.MeleeHit;

    private static bool HasDamage(Dictionary<string, object?> values)
        => values.TryGetValue("damage", out var amount) && amount switch
        {
            FixedPoint2 damage => damage > 0,
            int damage => damage > 0,
            float damage => damage > 0,
            _ => false,
        };

    internal LogImpact CMUImpact(LogType type, LogImpact impact, Dictionary<string, object?> values)
    {
        if (impact == LogImpact.Extreme)
            return impact;

        if (type == LogType.Damaged && values.TryGetValue("newState", out var state) && state is MobState.Alive)
            return impact;

        if (type == LogType.Damaged && values.ContainsKey("triggeredBehaviors"))
            return impact;

        if (type is LogType.Damaged or LogType.ExplosionHit ||
            CMUCombatDamage(type) && HasDamage(values) ||
            type == LogType.Explosion && values.ContainsKey("user"))
            return LogImpact.Extreme;

        return type is LogType.DisarmedAction or LogType.DisarmedKnockdown or LogType.RMCTackle or LogType.ForceFeed
            ? LogImpact.High
            : impact;
    }

    // Explicit tiles and world positions take priority over participants, then the subject of a hit.
    private CMULogPoint[]? CMUCapture(LogType type, Dictionary<string, object?> values)
    {
        if (!_entMan.TrySystem(out TransformSystem? xform))
            return null;

        List<CMULogPoint>? points = null;
        var combat = CMUCombatDamage(type) && (HasDamage(values) || type == LogType.ExplosionHit);
        var best = -1;
        float? damage = values.GetValueOrDefault("damage") switch
        {
            FixedPoint2 d => d.Float(),
            int d => d,
            float d when float.IsFinite(d) => d,
            _ => null,
        };
        if (values.GetValueOrDefault("position") is Vector2i tile &&
            values.GetValueOrDefault("grid") is EntityStringRepresentation { Deleted: false } grid &&
            _entMan.TryGetComponent<MapGridComponent>(grid.Uid, out var gridComp) &&
            _entMan.TrySystem(out MapSystem? maps))
        {
            var pos = maps.GridTileToWorld(grid.Uid, gridComp, tile);
            if (pos.MapId != MapId.Nullspace)
            {
                points = [new CMULogPoint((int) pos.MapId, (int) MathF.Floor(pos.X),
                    (int) MathF.Floor(pos.Y), grid.Name ?? string.Empty, null)];
                best = 3;
            }
        }

        CMURecordedSpeech? speech = null;
        if (type == LogType.Chat && values.TryGetValue("spoken", out var spoken))
        {
            if (spoken is CMULogSpeech line)
            {
                speech = new(CMUSpokenText(line.Shown ?? line.Log), line.Style, line.LanguageIcon, line.Channel, line.Accent);
                values["spoken"] = line.Log;
            }
            else if (spoken is string action)
                speech = new(CMUSpokenText(action));
        }

        foreach (var (key, value) in values)
        {
            var role = key switch
            {
                "source" when type == LogType.BulletHit => CMUPointRole.Actor,
                "user" or "actor" or "shooter" or "attacker" => CMUPointRole.Actor,
                "target" or "subject" => CMUPointRole.Target,
                "entity" when type is LogType.Pickup or LogType.Drop or LogType.Throw or LogType.HitScanHit => CMUPointRole.Tool,
                "tool" or "used" or "weapon" or "gun" => CMUPointRole.Tool,
                "aim" => CMUPointRole.Aim,
                _ => CMUPointRole.Other,
            };
            var rank = role == CMUPointRole.Target ? 1 : 0;
            var track = 0;
            MapCoordinates coordinates;
            Guid? player = null;
            var name = string.Empty;
            switch (value)
            {
                case EntityStringRepresentation { Deleted: false } entity
                    when _entMan.TryGetComponent<TransformComponent>(entity.Uid, out var transform):
                    // A grid or map is a reference frame. Its origin is not an incident site.
                    if (_entMan.HasComponent<MapGridComponent>(entity.Uid) || _entMan.HasComponent<MapComponent>(entity.Uid))
                        continue;
                    coordinates = xform.GetMapCoordinates(entity.Uid, transform);
                    player = entity.Session?.UserId.UserId;
                    if (_entMan.HasComponent<ActorComponent>(entity.Uid) ||
                        _entMan.HasComponent<Content.Shared.Mobs.Components.MobStateComponent>(entity.Uid) ||
                        _entMan.HasComponent<Content.Shared.CMU14.Medical.Core.CMUHumanMedicalComponent>(entity.Uid) ||
                        _entMan.HasComponent<Content.Shared.Vehicle.Components.VehicleComponent>(entity.Uid))
                        track = _entMan.GetNetEntity(entity.Uid).Id;
                    if (combat && player != null)
                        CMULastCombatant = entity.Uid;
                    name = entity.Name ?? string.Empty;
                    break;
                case SerializablePlayer { Uid: { } uid } session
                    when _entMan.TryGetComponent<TransformComponent>(uid, out var attached):
                    coordinates = xform.GetMapCoordinates(uid, attached);
                    player = session.UserId;
                    track = _entMan.GetNetEntity(uid).Id;
                    name = session.Name ?? string.Empty;
                    break;
                case EntityCoordinates local when local.IsValid(_entMan):
                    rank = 2;
                    coordinates = xform.ToMapCoordinates(local);
                    break;
                case MapCoordinates map:
                    rank = 2;
                    coordinates = map;
                    break;
                default:
                    continue;
            }

            if (coordinates.MapId == MapId.Nullspace || !float.IsFinite(coordinates.X) || !float.IsFinite(coordinates.Y))
                continue;

            var point = new CMULogPoint((int) coordinates.MapId, (int) MathF.Floor(coordinates.X),
                (int) MathF.Floor(coordinates.Y), name.Length > 64 ? name[..64] : name, player, track, role,
                role == CMUPointRole.Actor ? speech : null,
                role == CMUPointRole.Target && CMUCombatDamage(type) ? damage : null,
                (ushort) ((int) ((coordinates.X - MathF.Floor(coordinates.X)) * 32) +
                    32 * (int) ((coordinates.Y - MathF.Floor(coordinates.Y)) * 32)));
            points ??= new List<CMULogPoint>(2);
            if (rank > best)
            {
                best = rank;
                points.Remove(point);
                if (points.Count == 8)
                    points.RemoveAt(7);
                points.Insert(0, point);
            }
            else if (points.Count < 8 && !points.Contains(point))
                points.Add(point);
        }

        return points?.ToArray();
    }

    private static string CMUSpokenText(string text) =>
        text.Length <= 480 ? text : text[..(char.IsHighSurrogate(text[479]) ? 479 : 480)] + "…";

    internal static CMULogPoint[]? CMUReadPoints(JsonDocument? json)
    {
        if (json == null || json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("cmuPoints", out var points) || points.ValueKind != JsonValueKind.Array)
            return null;

        // Early depressurization records only saved the grid origin, not the reported tile.
        if (json.RootElement.TryGetProperty("grid", out _) && json.RootElement.TryGetProperty("position", out _) &&
            !json.RootElement.TryGetProperty("cmuScene", out _))
            return null;

        return points.Deserialize<CMULogPoint[]>(JsonSerializerOptions.Web);
    }
}

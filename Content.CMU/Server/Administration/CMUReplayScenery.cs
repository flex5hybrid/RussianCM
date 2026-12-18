using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Administration.Logs;
using static Content.Shared.Administration.Logs.CMUIncidentReplay;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogsEui
{
    internal readonly record struct Scenery(CMULogPoint At, CMUIncidentScene Scene, short? Millis);

    // Prefer the closest event at the cursor. Fill in uncovered terrain from nearby snapshots
    // without duplicating moving people or inventing tiles outside the recorded area.
    private static async Task<(CMUIncidentScene? Scene, short? At, bool Reference)> LoadScenery(
        CMUIncidentSceneSystem recorder, AdminLogManager manager,
        int round, SharedAdminLog anchor, CMULogPoint origin, AdminLogManager.ReplaySlice page, CancellationToken token, bool dynamicItems)
    {
        var parts = new List<Scenery>();
        var attempts = 0;
        var sources = page.Logs.Prepend(anchor)
            .Where(log => log.Points is { Length: > 0 } p && p[0].Map == origin.Map &&
                Math.Abs(p[0].X - origin.X) <= MapRadius && Math.Abs(p[0].Y - origin.Y) <= MapRadius &&
                Math.Abs((log.Date - page.At).TotalMilliseconds) <= RadiusMs)
            .OrderBy(log => page.Center == 0 && log.Id == anchor.Id ? -1 :
                Math.Abs((log.Date - page.At).TotalMilliseconds) +
                450 * (Math.Abs(log.Points![0].X - origin.X) + Math.Abs(log.Points[0].Y - origin.Y)));
        foreach (var log in sources)
        {
            var p = log.Points![0];
            if (parts.Any(part => Math.Abs(part.At.X - p.X) < 3 && Math.Abs(part.At.Y - p.Y) < 3))
                continue;
            token.ThrowIfCancellationRequested();
            var scene = await manager.CMUGetScene(round, log.Id, token);
            if (scene != null)
                parts.Add(new(p, scene, (short) Math.Round((log.Date - page.At).TotalMilliseconds)));
            if (++attempts >= 5 || parts.Count >= 4)
                break;
        }
        if (parts.Count == 0 && anchor.Points![0] is var initial && initial.Map == origin.Map &&
            Math.Abs(initial.X - origin.X) <= MapRadius && Math.Abs(initial.Y - origin.Y) <= MapRadius &&
            await manager.CMUGetScene(round, anchor.Id, token) is { } background)
            parts.Add(new(initial, background, null));

        var count = parts.Count;
        recorder.AddTerrain(round, origin, page.At, parts);
        return parts.Count == 0 ? (null, null, false) : (ComposeScene(origin, parts, dynamicItems), parts[0].Millis, parts.Count > count);
    }

    internal static CMUIncidentScene ComposeScene(CMULogPoint origin, List<Scenery> parts, bool dynamicItems = false)
    {
        var floors = new List<string>();
        var tiles = new byte[MapWidth * MapWidth];
        var variants = new byte[tiles.Length];
        var symbols = new List<CMUSceneSymbol>();
        var objects = new List<byte>();
        var cells = new List<ushort>();
        var poses = new List<byte>();
        var symbolIds = new Dictionary<CMUSceneSymbol, int>();
        var actors = new List<CMUSceneActor>();
        var decals = new List<CMUSceneDecal>();
        var filled = new bool[tiles.Length];
        var truncated = false;
        foreach (var part in parts)
        {
            var scene = part.Scene;
            if (part.At.Map != origin.Map || scene.Tiles.Length != CMUIncidentScene.Width * CMUIncidentScene.Width)
                continue;
            truncated |= scene.Truncated;
            var projected = new int[scene.Tiles.Length];
            Array.Fill(projected, -1);
            for (var i = 0; i < projected.Length; i++)
            {
                var x = part.At.X - origin.X + i % CMUIncidentScene.Width - CMUIncidentScene.Radius + MapRadius;
                var y = part.At.Y - origin.Y + i / CMUIncidentScene.Width - CMUIncidentScene.Radius + MapRadius;
                if (x < 0 || x >= MapWidth || y < 0 || y >= MapWidth)
                    continue;
                var cell = x + y * MapWidth;
                if (filled[cell])
                    continue;
                filled[cell] = true;
                projected[i] = cell;
                var floor = scene.Tiles[i] - 1;
                if (floor < 0 || floor >= scene.Floors.Length)
                    continue;
                var id = scene.Floors[floor];
                var idx = floors.IndexOf(id);
                if (idx < 0)
                {
                    idx = floors.Count;
                    if (idx >= byte.MaxValue)
                    {
                        truncated = true;
                        continue;
                    }
                    floors.Add(id);
                }
                tiles[cell] = (byte) (idx + 1);
                if (scene.Variants is { } v && i < v.Length)
                    variants[cell] = v[i];
            }
            if (scene.Decals != null)
            {
                foreach (var stamp in scene.Decals)
                {
                    var original = stamp.X / 32 + stamp.Y / 32 * CMUIncidentScene.Width;
                    if (original < 0 || original >= projected.Length || projected[original] < 0)
                        continue;
                    var cell = projected[original];
                    decals.Add(stamp with
                    {
                        X = (short) (cell % MapWidth * 32 + stamp.X % 32),
                        Y = (short) (cell / MapWidth * 32 + stamp.Y % 32),
                    });
                }
            }
            for (var i = 0; i + 1 < scene.Objects.Length; i += 2)
            {
                var old = scene.Objects[i];
                if (old >= projected.Length || projected[old] < 0 || scene.Objects[i + 1] >= scene.Symbols.Length)
                    continue;
                var symbol = scene.Symbols[scene.Objects[i + 1]];
                if (dynamicItems && symbol.Kind == CMUSceneKind.Item)
                    continue;
                if (symbol.Kind is CMUSceneKind.Item or CMUSceneKind.Mob or CMUSceneKind.Vehicle &&
                    (part.Millis == null || part.Scene != parts[0].Scene))
                    continue;
                // At most 16 non-overlapping 9×9 regions plus the four incident snapshots.
                if (!symbolIds.TryGetValue(symbol, out var id))
                {
                    symbolIds.Add(symbol, id = symbols.Count);
                    symbols.Add(symbol);
                }

                // Actors only come from the primary 9×9 snapshot, before any background objects.
                if (scene.Actors != null && Array.Find(scene.Actors, a => a.ObjectIndex == i / 2) is { } actor)
                    actors.Add(actor with { ObjectIndex = (byte) cells.Count });
                cells.Add((ushort) projected[old]);
                objects.Add((byte) (id >> 8));
                objects.Add((byte) id);
                var pos = 3 * (i / 2);
                if (scene.Poses is { } p && pos + 2 < p.Length)
                    poses.AddRange([p[pos], p[pos + 1], p[pos + 2]]);
                else
                    poses.AddRange([16, 16, 0]);
            }
        }
        return new(parts[0].Scene.Area, floors.ToArray(), tiles, symbols.ToArray(), objects.ToArray(),
            truncated, poses.ToArray(), variants, actors.ToArray(), decals.ToArray(), cells.ToArray(), filled);
    }
}

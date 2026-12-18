using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Administration.Logs;
using static Content.Shared.Administration.Logs.CMUIncidentReplay;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogsEui
{
    internal readonly record struct Scenery(CMULogPoint At, CMUIncidentScene Scene, short? Millis, bool Map = false);

    // Prefer the closest event at the cursor. Fill in uncovered terrain from nearby snapshots
    // without duplicating moving people or inventing tiles outside the recorded area.
    private static async Task<(CMUIncidentScene? Scene, short? At, bool Reference)> LoadScenery(
        CMUIncidentSceneSystem recorder, AdminLogManager manager,
        int round, SharedAdminLog anchor, CMULogPoint origin, AdminLogManager.ReplaySlice page, CancellationToken token, bool dynamicItems,
        DateTime displayed)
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
        recorder.AddTerrain(round, origin, displayed, parts, page.At);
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
        var fixtures = new List<CMUFixtureTiming>();
        var tileChanges = new List<CMUTileChange>();
        var truncated = false;
        // Actor portraits can still come from the primary incident, but an incidental
        // snapshot must never overwrite a recorded map tile or hide its other layers.
        var mapped = new bool[tiles.Length];
        foreach (var part in parts)
        {
            if (!part.Map || part.At.Map != origin.Map)
                continue;
            for (var y = -CMUIncidentScene.Radius; y <= CMUIncidentScene.Radius; y++)
            for (var x = -CMUIncidentScene.Radius; x <= CMUIncidentScene.Radius; x++)
            {
                var px = part.At.X - origin.X + MapRadius + x;
                var py = part.At.Y - origin.Y + MapRadius + y;
                if (px >= 0 && py >= 0 && px < MapWidth && py < MapWidth)
                    mapped[px + py * MapWidth] = true;
            }
        }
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
                projected[i] = cell;
                if (!part.Map && mapped[cell])
                    continue;
                filled[cell] = true;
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
            if (scene.TileChanges != null)
            {
                foreach (var tile in scene.TileChanges)
                {
                    if (projected[tile.Cell] >= 0)
                        tileChanges.Add(tile with { Cell = (ushort) projected[tile.Cell] });
                }
            }
            if (scene.Decals != null)
            {
                foreach (var stamp in scene.Decals)
                {
                    var original = stamp.X / 32 + stamp.Y / 32 * CMUIncidentScene.Width;
                    if (original < 0 || original >= projected.Length || projected[original] < 0)
                        continue;
                    var cell = projected[original];
                    if (!part.Map && mapped[cell])
                        continue;
                    decals.Add(stamp with
                    {
                        X = (short) (cell % MapWidth * 32 + stamp.X % 32),
                        Y = (short) (cell / MapWidth * 32 + stamp.Y % 32),
                    });
                }
            }
            var timed = scene.Fixtures?.ToDictionary(t => t.Index);
            for (var i = 0; i + 1 < scene.Objects.Length; i += 2)
            {
                var old = scene.CellAt(i / 2);
                var symbolId = scene.SymbolAt(i / 2);
                if (old >= projected.Length || projected[old] < 0 || symbolId >= scene.Symbols.Length)
                    continue;
                var symbol = scene.Symbols[symbolId];
                if (!part.Map && mapped[projected[old]] && symbol.Kind is not (CMUSceneKind.Mob or CMUSceneKind.Vehicle))
                    continue;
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
                if (timed != null && timed.TryGetValue(i / 2, out var timing))
                    fixtures.Add(timing with { Index = cells.Count });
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
            truncated, poses.ToArray(), variants, actors.ToArray(), decals.ToArray(), cells.ToArray(), filled,
            fixtures.Count > 0 ? fixtures.ToArray() : null, tileChanges.Count > 0 ? tileChanges.ToArray() : null);
    }
}

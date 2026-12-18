using System.Numerics;
using System.Linq;
using Content.Shared.Decals;
using Content.Shared.CMU14.Cables;
using Content.Shared.Maps;
using Content.Shared._RMC14.Areas;
using Content.Shared.Administration.Logs;
using Content.Shared.Body;
using Content.Shared.Clothing.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Inventory;
using Content.Shared.Standing;
using Robust.Shared.Prototypes;
using Content.Shared.Doors.Components;
using Content.Shared.Ghost.Components;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.SubFloor;
using Content.Shared.Wall;
using Content.Shared.Wires;
using Content.Server.Power.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using static Content.Shared.Administration.Logs.CMUIncidentScene;

namespace Content.Server.Administration.Logs;

/// <summary>Capture only nearby world objects. Never enter inventories, or query live state on playback.</summary>
public sealed partial class CMUIncidentSceneSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedDecalSystem _decals = default!;
    [Dependency] private AreaSystem _areas = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MapSystem _maps = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedVisualBodySystem _bodies = default!;

    private bool UnderFloor(EntityUid uid, TransformComponent transform)
    {
        if (!transform.Anchored || TryComp<CableLayerComponent>(uid, out var cable) && !cable.Buried)
            return false;
        // The same rule as SharedSubFloorHideSystem. A pipe-shaped object can
        // also be a surface fixture and has no SubFloorHide in that case.
        if (!TryComp<SubFloorHideComponent>(uid, out var hide))
            return false;
        if (transform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var component) ||
            !_maps.TryGetTileRef(grid, component, _transform.GetWorldPosition(uid), out var floor))
            return hide.IsUnderCover;
        return !floor.Tile.IsEmpty && _tiles[floor.Tile.TypeId] is ContentTileDefinition
            { IsSubFloor: false, CMUShowsSubfloor: false };
    }

    internal CMUIncidentScene Capture(CMULogPoint point, bool terrainOnly = false)
    {
        var origin = new MapCoordinates(point.X + 0.5f, point.Y + 0.5f, new MapId(point.Map));
        var floors = new List<string>();
        var tiles = new byte[Width * Width];
        byte[]? variants = null;
        var area = string.Empty;
        CMUSceneDecal[]? decals = null;
        var bounds = Box2.CenteredAround(origin.Position, new Vector2(Width));
        var nearby = _lookup.GetEntitiesIntersecting(origin.MapId, bounds, LookupFlags.Uncontained | LookupFlags.Approximate);
        // A terrain region can straddle the edge of a ship. Its centre can be in space
        // even when a neighbouring tile contains an entire section of wall.
        var found = _maps.TryFindGridAt(origin, out var uid, out var grid);
        if (!found && terrainOnly)
        {
            for (var cell = 0; cell < tiles.Length && !found; cell++)
            {
                var at = origin.Position + new Vector2(cell % Width - Radius, cell / Width - Radius);
                found = _maps.TryFindGridAt(new MapCoordinates(at, origin.MapId), out uid, out grid);
            }
        }
        if (found && grid != null)
        {
            var tile = _maps.TileIndicesFor(uid, grid, origin);
            if (_areas.TryGetArea((uid, grid, null), tile, out _, out var prototype))
                area = prototype.Name;
            else
                area = Name(uid);

            // Painted grates, cable decals and floor markings are grid data, not entities.
            // Coordinates are in 1/32 tiles measured from the southwest corner of this scene.
            var local = Vector2.Transform(origin.Position, _transform.GetInvWorldMatrix(uid));
            var stamps = _decals.GetDecalsIntersecting(uid, Box2.CenteredAround(local, new Vector2(Width + 2)));
            if (stamps.Count > 0)
            {
                var matrix = _transform.GetWorldMatrix(uid);
                var rotation = _transform.GetWorldRotation(uid);
                var corner = origin.Position - new Vector2(Width * 0.5f);
                var recorded = new List<CMUSceneDecal>();
                foreach (var (_, stamp) in stamps.OrderBy(s => s.Decal.ZIndex))
                {
                    var start = Vector2.Transform(stamp.Coordinates + new Vector2(0.5f), matrix) - corner;
                    if (start.X < 0 || start.Y < 0 || start.X >= Width || start.Y >= Width)
                        continue;
                    recorded.Add(new(stamp.Id, (short) (start.X * 32), (short) (start.Y * 32),
                        (float) (stamp.Angle + rotation).Theta, stamp.Color?.ToHex()));
                    if (recorded.Count == 48)
                        break;
                }
                decals = recorded.ToArray();
            }

            // Sample world tile centres, including on translated or rotated ship grids.
            for (var cell = 0; cell < tiles.Length; cell++)
            {
                var at = origin.Position + new Vector2(cell % Width - Radius, cell / Width - Radius);
                if (!_maps.TryGetTileRef(uid, grid, at, out var floor) || floor.Tile.IsEmpty)
                    continue;
                // Anchored walls and detail sprites can have no broadphase proxy.
                foreach (var anchored in _maps.GetAnchoredEntities(uid, grid, floor.GridIndices))
                    nearby.Add(anchored);
                var id = _tiles[floor.Tile.TypeId].ID;
                var index = floors.IndexOf(id);
                if (index == -1)
                {
                    index = floors.Count;
                    floors.Add(id);
                }
                tiles[cell] = (byte) (index + 1);
                if (floor.Tile.Variant != 0)
                    (variants ??= new byte[tiles.Length])[cell] = floor.Tile.Variant;
            }
        }

        var candidates = new List<(byte Cell, int Distance, CMUSceneSymbol Symbol, EntityUid Uid, Vector2 Position)>();
        foreach (var entity in nearby)
        {
            if (!TryComp(entity, out MetaDataComponent? meta) || meta.EntityPrototype is not { } prototype ||
                !TryComp(entity, out TransformComponent? xform) || xform.MapID != origin.MapId ||
                TerminatingOrDeleted(entity) || HasComp<MapGridComponent>(entity) || HasComp<MapComponent>(entity) ||
                HasComp<GhostComponent>(entity) || HasComp<AreaComponent>(entity) ||
                IsVehicleMarker(entity) ||
                _containers.IsEntityInContainer(entity))
                continue;

            // Installed items, including pipes, belong to the map. Loose objects and
            // actors have their own timed records and must not be frozen onto the floor.
            if (terrainOnly && (!xform.Anchored ||
                HasComp<MobStateComponent>(entity) || IsVehicle(entity)))
                continue;
            var pos = _transform.GetWorldPosition(entity);
            var x = (int) MathF.Floor(pos.X) - point.X;
            var y = (int) MathF.Floor(pos.Y) - point.Y;
            if (x < -Radius || x > Radius || y < -Radius || y > Radius)
                continue;

            CMUSceneKind kind;
            byte? cable = null;
            if (HasComp<CableVisComponent>(entity) &&
                _appearance.TryGetData<WireVisDirFlags>(entity, WireVisVisuals.ConnectedMask, out var mask))
                cable = (byte) mask;

            if (UnderFloor(entity, xform))
                kind = CMUSceneKind.Subfloor;
            else if (IsVehicle(entity))
                kind = CMUSceneKind.Vehicle;
            else if (HasComp<MobStateComponent>(entity))
                kind = CMUSceneKind.Mob;
            else if (TryComp<DoorComponent>(entity, out var door))
                kind = door.State == DoorState.Open ? CMUSceneKind.OpenDoor : CMUSceneKind.Door;
            else if (HasComp<WallComponent>(entity))
                kind = CMUSceneKind.Wall;
            else if (!xform.Anchored && (HasComp<ItemComponent>(entity) || HasComp<PhysicsComponent>(entity)))
                kind = CMUSceneKind.Item;
            // Catwalks, grates and decorative cable runs often have a transform but no physics body.
            else if (xform.Anchored)
                kind = CMUSceneKind.Structure;
            else
                continue;

            if (terrainOnly)
                _fixtures[entity] = Region.At(point.Map, pos.X, pos.Y);
            var name = meta.EntityName;
            if (name.Length > 80)
                name = name[..80];
            candidates.Add(((byte) ((y + Radius) * Width + x + Radius), x * x + y * y,
                new CMUSceneSymbol(prototype.ID, name, kind, cable), entity, pos));
        }

        // Retain people and nearby objects first, even on tiles with large piles of discarded gear.
        candidates.Sort(static (a, b) =>
        {
            var mob = (b.Symbol.Kind is CMUSceneKind.Mob or CMUSceneKind.Vehicle)
                .CompareTo(a.Symbol.Kind is CMUSceneKind.Mob or CMUSceneKind.Vehicle);
            if (mob != 0)
                return mob;
            static bool Boundary(CMUSceneKind kind) => kind is CMUSceneKind.Wall or CMUSceneKind.Door or CMUSceneKind.OpenDoor;
            var boundary = Boundary(b.Symbol.Kind).CompareTo(Boundary(a.Symbol.Kind));
            if (boundary != 0)
                return boundary;
            var distance = a.Distance.CompareTo(b.Distance);
            return distance != 0 ? distance : a.Cell.CompareTo(b.Cell);
        });
        var symbols = new List<CMUSceneSymbol>();
        // A full map region can contain several layers on every tile. The compact
        // event snapshot format only needs a byte, the map can use both bytes for IDs.
        var count = terrainOnly ? candidates.Count : Math.Min(MaxObjects, candidates.Count);
        var objects = new byte[2 * count];
        var replayCells = terrainOnly ? new ushort[count] : null;
        var poses = new byte[3 * (objects.Length / 2)];
        List<CMUSceneActor>? actors = null;
        for (var i = 0; i < objects.Length / 2; i++)
        {
            var entry = candidates[i];
            var index = symbols.IndexOf(entry.Symbol);
            if (index < 0)
            {
                index = symbols.Count;
                symbols.Add(entry.Symbol);
            }
            if (replayCells != null)
                replayCells[i] = entry.Cell;
            objects[2 * i] = replayCells == null ? entry.Cell : (byte) (index >> 8);
            objects[2 * i + 1] = (byte) index;
            poses[3 * i] = (byte) ((entry.Position.X - MathF.Floor(entry.Position.X)) * 32);
            poses[3 * i + 1] = (byte) ((entry.Position.Y - MathF.Floor(entry.Position.Y)) * 32);
            var radians = _transform.GetWorldRotation(entry.Uid).Theta;
            poses[3 * i + 2] = unchecked((byte) (int) Math.Round(radians * 256 / Math.Tau));
            if (entry.Symbol.Kind == CMUSceneKind.Vehicle)
                (actors ??= new List<CMUSceneActor>()).Add(new((byte) i, null, false, 0, null, null,
                    [], [], GetNetEntity(entry.Uid).Id));
            else if (entry.Symbol.Kind == CMUSceneKind.Mob && CaptureActor(entry.Uid, (byte) i) is { } actor)
                (actors ??= new List<CMUSceneActor>()).Add(actor);
        }

        return new CMUIncidentScene(area, floors.ToArray(), tiles, symbols.ToArray(), objects,
            candidates.Count > count, poses, variants, actors?.ToArray(), decals, replayCells);
    }

    private void CaptureWorn(EntityUid uid, List<CMUSceneGear> gear)
    {
        const SlotFlags worn = SlotFlags.WITHOUT_POCKET & ~(SlotFlags.IDCARD | SlotFlags.SUITSTORAGE | SlotFlags.PREVENTEQUIP);
        if (_inventory.TryGetContainerSlotEnumerator(uid, out var slots, worn))
        {
            while (gear.Count < 16 && slots.MoveNext(out var container, out var slot))
            {
                if (container.ContainedEntity is { } item &&
                    TryComp<ClothingComponent>(item, out var clothing) &&
                    MetaData(item).EntityPrototype is { } proto)
                    gear.Add(new CMUSceneGear(slot.Name, proto.ID, clothing.EquippedPrefix, null));
            }
        }
    }

    private CMUSceneActor CapturePortrait(EntityUid uid)
    {
        string? doll = null;
        string? skin = null;
        string? eyes = null;
        byte sex = 0;
        var marks = new List<CMUSceneMark>();
        if (TryComp<HumanoidProfileComponent>(uid, out var humanoid) &&
            _prototypes.TryIndex<SpeciesPrototype>(humanoid.Species, out var species))
        {
            doll = species.DollPrototype.Id;
            sex = (byte) humanoid.Sex;
            if (_bodies.TryGatherMarkingsData(uid, null, out var profiles, out _, out var applied))
            {
                foreach (var profile in profiles.Values)
                {
                    skin = profile.SkinColor.ToHex();
                    eyes = profile.EyeColor.ToHex();
                    break;
                }

                foreach (var (organ, layers) in applied)
                foreach (var (layer, markings) in layers)
                foreach (var mark in markings)
                {
                    if (marks.Count >= 16 || mark.MarkingColors.Count > 12)
                        continue;
                    var colors = new string[mark.MarkingColors.Count];
                    for (var j = 0; j < colors.Length; j++)
                        colors[j] = mark.MarkingColors[j].ToHex();
                    marks.Add(new CMUSceneMark(organ.Id, (int) layer, mark.MarkingId.Id, colors));
                }
            }
        }

        return new(0, doll, false, sex, skin, eyes, marks.ToArray(), []);
    }

    private CMUSceneActor? CaptureActor(EntityUid uid, byte index)
    {
        var prone = TryComp<StandingStateComponent>(uid, out var standing) && !standing.Standing;
        var portrait = CapturePortrait(uid);
        var gear = new List<CMUSceneGear>();
        CaptureWorn(uid, gear);

        if (TryComp<HandsComponent>(uid, out var hands) && hands.ShowInHands)
        {
            foreach (var (id, hand) in _hands.EnumerateHandsInSortedOrder((uid, hands)))
            {
                if (gear.Count < 20 && _hands.TryGetHeldItem((uid, hands), id, out var held, true) &&
                    TryComp<ItemComponent>(held, out var item) && MetaData(held.Value).EntityPrototype is { } proto)
                    gear.Add(HeldVisual(held.Value, id, proto.ID, item.HeldPrefix, (byte) hand.Location));
            }
        }
        var track = RecordsMovement(uid) ? GetNetEntity(uid).Id : 0;
        if (track == 0 && portrait.Doll == null && gear.Count == 0 && !prone)
            return null;
        return portrait with
        {
            ObjectIndex = index, Prone = prone, Gear = gear.ToArray(), Track = track, Body = CaptureBody(uid),
        };
    }
}

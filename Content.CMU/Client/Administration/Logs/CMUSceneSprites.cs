using System.Numerics;
using Content.Client.IconSmoothing;
using Content.Client.CMU14.Medical.Presentation.Visuals;
using Content.Shared.Administration.Logs;
using Content.Shared.Body;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Doors.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Decals;
using Content.Shared.Wires;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Client.Administration.UI.Logs;

/// <summary>
/// A small, private set of client-only preview entities. The draw calls use the same SpriteComponent
/// as world rendering, but do not depend on the current round or the viewer's visibility range.
/// </summary>
internal sealed partial class CMUIncidentMap
{
    private readonly record struct PlacedSprite(EntityUid Uid, int Cell, Vector2 Offset, Angle Facing, int Depth, int Track, bool Covered = false, CMUFloorItem? Ground = null);

    private readonly List<PlacedSprite> _drawOrder = new();
    private readonly List<EntityUid> _previews = new();
    private readonly List<(Texture Texture, Vector2 Center, float Angle, Color Tint)> _decals = new();

    internal int PlacedCount => _drawOrder.Count;
    internal EntityUid PreviewAt(int cell) => _drawOrder.Find(entry => entry.Cell == cell).Uid;

    internal void ClearSprites()
    {
        _drawOrder.Clear();
        _groundItems = [];
        _decals.Clear();
        _moving.Clear();
        ClearBubbles();
        if (_previews.Count == 0)
            return;

        var entities = IoCManager.Resolve<IEntityManager>();
        foreach (var uid in _previews)
        {
            if (entities.EntityExists(uid))
                entities.DeleteEntity(uid);
        }
        _previews.Clear();
    }

    // Detached test controls can be disposed without having an EUI. In-game, CloseReview also releases these.
    [Obsolete("Use ClearSprites when closing the incident review.")]
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            ClearSprites();
        base.Dispose(disposing);
    }

    private void BuildSprites(CMUIncidentScene scene, IPrototypeManager prototypes)
    {
        var entities = IoCManager.Resolve<IEntityManager>();
        var sprites = entities.System<SpriteSystem>();
        var appearance = entities.System<AppearanceSystem>();
        var smoothing = entities.System<IconSmoothSystem>();
        if (scene.Decals != null)
        {
            foreach (var stamp in scene.Decals)
            {
                if (!prototypes.TryIndex<DecalPrototype>(stamp.Prototype, out var proto))
                    continue;
                var texture = sprites.Frame0(proto.Sprite);
                var center = new Vector2(stamp.X / 32f, Side - stamp.Y / 32f);
                _decals.Add((texture, center, stamp.Angle,
                    stamp.Tint == null ? Color.White : Color.FromHex(stamp.Tint, Color.White)));
            }
        }
        var instances = new Dictionary<int, EntityUid>();
        var neighbors = new Dictionary<int, List<EntityUid>>();

        for (var i = 0; i + 1 < scene.Objects.Length; i += 2)
        {
            var cell = scene.CellAt(i / 2);
            var symbolIndex = scene.SymbolAt(i / 2);
            if (cell >= Side * Side || symbolIndex >= scene.Symbols.Length)
                continue;
            var symbol = scene.Symbols[symbolIndex];
            var actor = scene.Actors == null ? null : Array.Find(scene.Actors, a => a.ObjectIndex == i / 2);
            var id = actor?.Doll is { } doll && prototypes.HasIndex<EntityPrototype>(doll) ? doll : symbol.Prototype;
            if (!prototypes.TryIndex<EntityPrototype>(id, out var proto) || !proto.Components.ContainsKey("Sprite"))
                continue;

            // Identical objects can share a sprite unless equipment or neighbouring tiles affect its layers.
            var unique = actor != null || proto.Components.ContainsKey("IconSmooth");
            if (unique || !instances.TryGetValue(symbolIndex, out var uid))
            {
                uid = entities.Spawn(id, MapCoordinates.Nullspace);
                _previews.Add(uid);
                if (!unique)
                    instances[symbolIndex] = uid;
                if (!entities.TryGetComponent(uid, out SpriteComponent? sprite))
                    continue;
                if (symbol.Kind is CMUSceneKind.Door or CMUSceneKind.OpenDoor &&
                    entities.HasComponent<AppearanceComponent>(uid))
                {
                    appearance.SetData(uid, DoorVisuals.State,
                        symbol.Kind == CMUSceneKind.OpenDoor ? DoorState.Open : DoorState.Closed);
                }

                if (symbol.CableMask is { } mask && entities.HasComponent<AppearanceComponent>(uid))
                    appearance.SetData(uid, WireVisVisuals.ConnectedMask, (WireVisDirFlags) mask);
                if (actor != null)
                    DressPreview(entities, prototypes, uid, actor);
                if (entities.TryGetComponent(uid, out AppearanceComponent? app))
                    appearance.OnChangeData(uid, sprite, app);
                sprites.ForceUpdate(uid);
            }

            if (!entities.TryGetComponent(uid, out SpriteComponent? component))
                continue;

            var offset = Vector2.Zero;
            var facing = Angle.Zero;
            var pose = i / 2 * 3;
            if (scene.Poses is { } poses && poses.Length >= pose + 3)
            {
                offset = new Vector2(poses[pose] / 32f - 0.5f, 0.5f - poses[pose + 1] / 32f);
                facing = new Angle(poses[pose + 2] * (Math.Tau / 256));
            }
            _drawOrder.Add(new PlacedSprite(uid, cell, offset, facing, component.DrawDepth, actor?.Track ?? 0, symbol.Kind == CMUSceneKind.Subfloor));
            if (entities.HasComponent<IconSmoothComponent>(uid))
            {
                if (!neighbors.TryGetValue(cell, out var stack))
                    neighbors[cell] = stack = new List<EntityUid>();
                stack.Add(uid);
            }
        }

        foreach (var entry in _drawOrder)
        {
            if (entities.HasComponent<IconSmoothComponent>(entry.Uid))
                smoothing.CMUConnectPreview(entry.Uid, entry.Cell, entry.Facing, Side, neighbors);
        }

        SortSprites();
    }

    private CMUFloorItem[] _groundItems = [];

    internal void SetGround(CMUFloorItem[]? ground)
    {
        if (ground == null)
            return;
        _groundItems = ground;
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        var entities = IoCManager.Resolve<IEntityManager>();
        var instances = new Dictionary<string, EntityUid>();
        foreach (var item in ground)
        {
            if (!instances.TryGetValue(item.Prototype, out var uid))
            {
                if (!prototypes.TryIndex<EntityPrototype>(item.Prototype, out var proto) || !proto.Components.ContainsKey("Sprite"))
                    continue;
                uid = entities.Spawn(item.Prototype, MapCoordinates.Nullspace);
                _previews.Add(uid);
                instances.Add(item.Prototype, uid);
                entities.System<SpriteSystem>().ForceUpdate(uid);
            }
            if (!entities.TryGetComponent(uid, out SpriteComponent? sprite))
                continue;
            var cell = item.X / 32 + item.Y / 32 * Side;
            var offset = new Vector2(item.X % 32 / 32f - 0.5f, 0.5f - item.Y % 32 / 32f);
            _drawOrder.Add(new PlacedSprite(uid, cell, offset, new Angle(item.Facing * Math.Tau / 256),
                sprite.DrawDepth, 0, Ground: item));
        }
        SortSprites();
    }

    private void SortSprites()
    {
        _drawOrder.Sort((a, b) =>
        {
            var depth = a.Depth.CompareTo(b.Depth);
            if (depth != 0)
                return depth;
            var y = (b.Cell / Side - b.Offset.Y).CompareTo(a.Cell / Side - a.Offset.Y);
            return y != 0 ? y : a.Uid.CompareTo(b.Uid);
        });
    }

    private void DressPreview(IEntityManager entities, IPrototypeManager prototypes, EntityUid uid, CMUSceneActor actor)
    {
        if (entities.HasComponent<VisualBodyComponent>(uid) && actor.Skin != null && actor.Eyes != null)
        {
            var body = entities.System<SharedVisualBodySystem>();
            body.ApplyProfile(uid, new OrganProfileData
            {
                Sex = (Sex) actor.Sex,
                SkinColor = Color.FromHex(actor.Skin, Color.White),
                EyeColor = Color.FromHex(actor.Eyes, Color.White),
            });
            var marks = new Dictionary<ProtoId<OrganCategoryPrototype>, Dictionary<HumanoidVisualLayers, List<Marking>>>();
            foreach (var mark in actor.Marks)
            {
                if (!prototypes.HasIndex<MarkingPrototype>(mark.Marking))
                    continue;
                if (!marks.TryGetValue(mark.Organ, out var layers))
                    marks[mark.Organ] = layers = new Dictionary<HumanoidVisualLayers, List<Marking>>();
                var layer = (HumanoidVisualLayers) mark.Layer;
                if (!layers.TryGetValue(layer, out var list))
                    layers[layer] = list = new List<Marking>();
                var colors = new Color[mark.Colors.Length];
                for (var i = 0; i < colors.Length; i++)
                    colors[i] = Color.FromHex(mark.Colors[i], Color.White);
                list.Add(new Marking(mark.Marking, colors));
            }
            body.ApplyMarkings(uid, marks);
        }

        EquipPreview(entities, prototypes, uid, actor.Gear);
        if (actor.Body != null)
            entities.System<CMUMedicalOverlayVisualsSystem>().SetReplayBody(uid, actor.Body);
        if (actor.Prone)
            entities.System<SpriteSystem>().SetRotation(uid, Angle.FromDegrees(90));
    }

    private void EquipPreview(IEntityManager entities, IPrototypeManager prototypes, EntityUid uid, CMUSceneGear[] gear)
    {
        var inventory = entities.System<InventorySystem>();
        var hands = entities.System<SharedHandsSystem>();
        var containers = entities.System<SharedContainerSystem>();
        foreach (var part in gear)
        {
            if (!prototypes.HasIndex<EntityPrototype>(part.Prototype))
                continue;
            if (part.Hand == null && !inventory.TryGetSlot(uid, part.Slot, out _))
                continue;
            var item = entities.Spawn(part.Prototype, MapCoordinates.Nullspace);
            _previews.Add(item);
            if (part.Hand is { } location && entities.TryGetComponent(uid, out HandsComponent? handComp))
            {
                if (!hands.TryGetHand((uid, handComp), part.Slot, out _))
                    hands.AddHand((uid, handComp), part.Slot, (HandLocation) location);
                if (entities.TryGetComponent(item, out ItemComponent? held))
                    entities.System<SharedItemSystem>().SetHeldPrefix(item, part.Prefix, component: held);
                // Insertion runs the standard in-hand visuals without a pickup animation or player action.
                if (containers.TryGetContainer(uid, part.Slot, out var container))
                    containers.Insert(item, container);
            }
            else if (part.Hand == null && entities.TryGetComponent(item, out ClothingComponent? worn))
            {
                entities.System<ClothingSystem>().SetEquippedPrefix(item, part.Prefix, worn);
                inventory.TryEquip(uid, item, part.Slot, silent: true, force: true);
            }
        }
    }

    private void ReplaceOutfit(EntityUid uid, CMUSceneGear[] previous, CMUSceneGear[] current)
    {
        if (previous.AsSpan().SequenceEqual(current))
            return;
        var entities = IoCManager.Resolve<IEntityManager>();
        var inventory = entities.System<InventorySystem>();
        foreach (var part in previous)
        {
            if (Array.IndexOf(current, part) < 0 && inventory.TryGetSlotEntity(uid, part.Slot, out var item) &&
                item is { } equipment && _previews.Remove(equipment))
                entities.DeleteEntity(equipment);
        }
        EquipPreview(entities, IoCManager.Resolve<IPrototypeManager>(), uid,
            Array.FindAll(current, part => Array.IndexOf(previous, part) < 0));
        entities.System<SpriteSystem>().ForceUpdate(uid);
    }

    private void ReplaceHands(EntityUid uid, CMUSceneGear[] gear)
    {
        var entities = IoCManager.Resolve<IEntityManager>();
        if (!entities.TryGetComponent(uid, out HandsComponent? hands))
            return;
        var system = entities.System<SharedHandsSystem>();
        foreach (var (id, _) in system.EnumerateHandsInSortedOrder((uid, hands)))
        {
            if (system.TryGetHeldItem((uid, hands), id, out var item) && _previews.Remove(item.Value))
                entities.DeleteEntity(item.Value);
        }
        EquipPreview(entities, IoCManager.Resolve<IPrototypeManager>(), uid, gear);
        entities.System<SpriteSystem>().ForceUpdate(uid);
    }

    private void DrawSprites(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        var entities = IoCManager.Resolve<IEntityManager>();
        var scale = new Vector2(size / EyeManager.PixelsPerMeter);
        if (_decals.Count > 0)
        {
            var original = handle.GetTransform();
            foreach (var (texture, center, angle, tint) in _decals)
            {
                var dimensions = new Vector2(texture.Width, texture.Height) * scale;
                var pivot = corner + center * size + (dimensions - new Vector2(size)) * new Vector2(0.5f, -0.5f);
                handle.SetTransform(Matrix3x2.CreateRotation(-angle, pivot) * original);
                handle.DrawTextureRect(texture, UIBox2.FromDimensions(pivot - dimensions / 2, dimensions), tint);
            }
            handle.SetTransform(original);
        }
        foreach (var entry in _drawOrder)
        {
            if (entry.Ground is { } item && (_millis < item.Start || _millis >= item.End))
                continue;
            if (entry.Cell < 0 || entry.Covered && !ShowSubfloor || !entities.TryGetComponent(entry.Uid, out SpriteComponent? sprite))
                continue;
            var center = new Vector2(entry.Cell % Side + 0.5f, Side - 0.5f - entry.Cell / Side);
            var point = corner + (center + entry.Offset) * size;
            handle.DrawEntity(entry.Uid, point, scale, entry.Facing, sprite: sprite);
        }
    }
}

using System.Numerics;
using Content.Client.IconSmoothing;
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
    private readonly record struct PlacedSprite(EntityUid Uid, int Cell, Vector2 Offset, Angle Facing, int Depth, int Track);

    private readonly List<PlacedSprite> _drawOrder = new();
    private readonly List<EntityUid> _previews = new();

    internal int PlacedCount => _drawOrder.Count;
    internal EntityUid PreviewAt(int cell) => _drawOrder.Find(entry => entry.Cell == cell).Uid;

    internal void ClearSprites()
    {
        _drawOrder.Clear();
        _moving.Clear();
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
        var instances = new Dictionary<int, EntityUid>();
        var neighbors = new Dictionary<int, List<EntityUid>>();

        for (var i = 0; i + 1 < scene.Objects.Length; i += 2)
        {
            var cell = scene.Objects[i];
            var symbolIndex = scene.Objects[i + 1];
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
            _drawOrder.Add(new PlacedSprite(uid, cell, offset, facing, component.DrawDepth, actor?.Track ?? 0));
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

    private void SortSprites()
    {
        _drawOrder.Sort(static (a, b) =>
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

        var inventory = entities.System<InventorySystem>();
        var hands = entities.System<SharedHandsSystem>();
        var containers = entities.System<SharedContainerSystem>();
        foreach (var part in actor.Gear)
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
        if (actor.Prone)
            entities.System<SpriteSystem>().SetRotation(uid, Angle.FromDegrees(90));
    }

    private void DrawSprites(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        var entities = IoCManager.Resolve<IEntityManager>();
        var scale = new Vector2(size / EyeManager.PixelsPerMeter);
        foreach (var entry in _drawOrder)
        {
            if (entry.Cell < 0 || !entities.TryGetComponent(entry.Uid, out SpriteComponent? sprite))
                continue;
            var center = new Vector2(entry.Cell % Side + 0.5f, Side - 0.5f - entry.Cell / Side);
            var point = corner + (center + entry.Offset) * size;
            handle.DrawEntity(entry.Uid, point, scale, entry.Facing, sprite: sprite);
        }
    }
}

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
using Content.Shared.Wieldable.Components;
using Content.Shared.SubFloor;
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
    private readonly record struct PlacedSprite(EntityUid Uid, int Cell, Vector2 Offset, Angle Facing, int Depth, int Track, bool Covered = false, CMUFloorItem? Ground = null, int Fixture = -1);

    private readonly List<PlacedSprite> _drawOrder = new();
    private readonly HashSet<int> _hiddenFixtures = new();
    private readonly HashSet<EntityUid> _covered = new();
    private readonly HashSet<EntityUid> _partial = new();

    internal bool UtilityVisible(EntityUid uid) =>
        !_covered.Contains(uid) || ShowSubfloor || _partial.Contains(uid);

    private void RefreshUtilities()
    {
        if (_covered.Count == 0)
            return;
        var entities = IoCManager.Resolve<IEntityManager>();
        var appearance = entities.System<AppearanceSystem>();
        foreach (var uid in _covered)
        {
            if (!entities.TryGetComponent(uid, out AppearanceComponent? app) ||
                !entities.TryGetComponent(uid, out SpriteComponent? sprite))
                continue;
            appearance.SetData(uid, SubFloorVisuals.Covered, !ShowSubfloor, app);
            appearance.OnChangeData(uid, sprite, app);
            entities.System<SpriteSystem>().ForceUpdate(uid);
        }
    }
    private readonly HashSet<EntityUid> _previews = new();
    private readonly Dictionary<CMUSceneSymbol, Stack<EntityUid>> _scenery = new();
    private readonly List<(Texture Texture, Vector2 Center, float Angle, Color Tint)> _decals = new();

    internal int PlacedCount => _drawOrder.Count;
    internal EntityUid PreviewAt(int cell) => _drawOrder.Find(entry => entry.Cell == cell && !_hiddenFixtures.Contains(entry.Fixture)).Uid;

    internal void ClearSprites()
    {
        _drawOrder.Clear();
        _hiddenFixtures.Clear();
        _scenery.Clear();
        _animations.Clear();
        _covered.Clear();
        _partial.Clear();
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

    private void BuildSprites(CMUIncidentScene scene, IPrototypeManager prototypes, CMUIncidentMap? previous)
    {
        var entities = IoCManager.Resolve<IEntityManager>();
        var sprites = entities.System<SpriteSystem>();
        var appearance = entities.System<AppearanceSystem>();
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
                // Transfer ownership only for matching fixtures. Smoothing is recalculated
                // below since this page may have a different set of neighbours.
                var fixture = actor == null && symbol.Kind is not (CMUSceneKind.Mob or CMUSceneKind.Vehicle or CMUSceneKind.Item);
                if (!fixture || previous == null || !previous._scenery.TryGetValue(symbol, out var pool) ||
                    !pool.TryPop(out uid) || !previous._previews.Remove(uid) || !entities.EntityExists(uid))
                    uid = entities.Spawn(id, MapCoordinates.Nullspace);
                else if (previous._animations.Remove(uid, out var animations))
                    _animations.Add(uid, animations);
                if (fixture)
                {
                    if (!_scenery.TryGetValue(symbol, out var available))
                        _scenery.Add(symbol, available = new());
                    available.Push(uid);
                }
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

                if (symbol.Kind == CMUSceneKind.Subfloor)
                {
                    _covered.Add(uid);
                    if (entities.TryGetComponent(uid, out SubFloorHideComponent? hide) &&
                        entities.HasComponent<AppearanceComponent>(uid))
                    {
                        if (hide.VisibleLayers.Count > 0)
                            _partial.Add(uid);
                        appearance.SetData(uid, SubFloorVisuals.Covered, !ShowSubfloor);
                    }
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
            _drawOrder.Add(new PlacedSprite(uid, cell, offset, facing, component.DrawDepth, actor?.Track ?? 0,
                symbol.Kind == CMUSceneKind.Subfloor, Fixture: i / 2));
        }

        ConnectFixtures(entities);
        SortSprites();
    }

    private void ConnectFixtures(IEntityManager entities)
    {
        var smoothing = entities.System<IconSmoothSystem>();
        var neighbors = new Dictionary<int, List<EntityUid>>();
        foreach (var entry in _drawOrder)
        {
            if (entry.Fixture < 0 || _hiddenFixtures.Contains(entry.Fixture) || !entities.HasComponent<IconSmoothComponent>(entry.Uid))
                continue;
            if (!neighbors.TryGetValue(entry.Cell, out var stack))
                neighbors[entry.Cell] = stack = new List<EntityUid>();
            stack.Add(entry.Uid);
        }
        foreach (var entry in _drawOrder)
        {
            if (entry.Fixture >= 0 && !_hiddenFixtures.Contains(entry.Fixture) && entities.HasComponent<IconSmoothComponent>(entry.Uid))
                smoothing.CMUConnectPreview(entry.Uid, entry.Cell, entry.Facing, Side, neighbors);
        }
    }

    private bool SeekFixtures(int at)
    {
        if (_scene?.Fixtures == null)
            return false;
        var changed = false;
        foreach (var timing in _scene.Fixtures)
        {
            var show = timing.VisibleAt(at);
            if (show ? !_hiddenFixtures.Remove(timing.Index) : !_hiddenFixtures.Add(timing.Index))
                continue;
            var cell = _scene.CellAt(timing.Index);
            var symbol = _scene.Symbols[_scene.SymbolAt(timing.Index)];
            if (show)
                _objects[cell].Add(symbol);
            else
                _objects[cell].Remove(symbol);
            changed = true;
        }
        if (changed)
            ConnectFixtures(IoCManager.Resolve<IEntityManager>());
        return changed;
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

    private int CompareSprites(PlacedSprite a, PlacedSprite b)
    {
        var depth = a.Depth.CompareTo(b.Depth);
        if (depth != 0)
            return depth;
        var y = (b.Cell / Side - b.Offset.Y).CompareTo(a.Cell / Side - a.Offset.Y);
        return y != 0 ? y : a.Uid.CompareTo(b.Uid);
    }

    private void SortSprites()
    {
        // Most frames move actors without changing their order relative to anything else.
        for (var i = 1; i < _drawOrder.Count; i++)
        {
            if (CompareSprites(_drawOrder[i - 1], _drawOrder[i]) <= 0)
                continue;
            _drawOrder.Sort(CompareSprites);
            break;
        }
    }

    private static void ApplyPortrait(IEntityManager entities, IPrototypeManager prototypes, EntityUid uid, CMUSceneActor actor)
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
    }

    private void DressPreview(IEntityManager entities, IPrototypeManager prototypes, EntityUid uid, CMUSceneActor actor)
    {
        ApplyPortrait(entities, prototypes, uid, actor);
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
                // Apply the same prefix and appearance as SharedWieldableSystem, without
                // playing sounds, changing movement or creating a second virtual weapon.
                var prefix = part.Prefix;
                if (entities.TryGetComponent(item, out WieldableComponent? weapon))
                {
                    if (part.Wielded)
                        prefix ??= weapon.WieldedInhandPrefix;
                    if (entities.HasComponent<AppearanceComponent>(item))
                        entities.System<AppearanceSystem>().SetData(item, WieldableVisuals.Wielded, part.Wielded);
                }
                if (containers.TryGetContainer(uid, part.Slot, out var container))
                    containers.Insert(item, container);
                if (entities.TryGetComponent(item, out ItemComponent? held))
                    entities.System<SharedItemSystem>().SetHeldPrefix(item, prefix, component: held);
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

    // Only take over looping layers that the engine would animate automatically.
    // Use the same time base across overlapping windows and both playback directions.
    private readonly Dictionary<EntityUid, (SpriteComponent Sprite, HashSet<SpriteComponent.Layer> Layers)> _animations = new();

    private void BindAnimations(IEntityManager entities, EntityUid uid)
    {
        if (!entities.TryGetComponent(uid, out SpriteComponent? sprite))
            return;
        foreach (var layer in sprite.LayerData)
        {
            if (!layer.AutoAnimated || !layer.Loop || layer.ActualState is not { IsAnimated: true, TotalDelay: > 0 })
                continue;
            if (!_animations.TryGetValue(uid, out var animation))
                _animations.Add(uid, animation = (sprite, new()));
            animation.Layers.Add(layer);
            entities.System<SpriteSystem>().LayerSetAutoAnimated(layer, false);
        }
    }

    private void SeekAnimations(SpriteSystem system, long millis)
    {
        var time = millis / 1000.0;
        foreach (var (sprite, layers) in _animations.Values)
        {
            // Layers can be removed or remapped on an equipment change. Only touch
            // layers still attached to this sprite, using their current RSI timing.
            foreach (var layer in sprite.LayerData)
            {
                if (!layers.Contains(layer) || !layer.Loop || layer.ActualState is not { IsAnimated: true, TotalDelay: > 0 } state)
                    continue;
                var phase = time % state.TotalDelay;
                system.LayerSetAnimationTime(layer, (float) (phase < 0 ? phase + state.TotalDelay : phase));
            }
        }
    }

    private void DrawSprites(DrawingHandleScreen handle, Vector2 corner, float size)
    {
        var entities = IoCManager.Resolve<IEntityManager>();
        var scale = new Vector2(size / EyeManager.PixelsPerMeter);
        var sprites = entities.System<SpriteSystem>();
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
        var depth = int.MinValue;
        foreach (var entry in _drawOrder)
        {
            if (entry.Depth > depth)
            {
                DrawFlashes(handle, corner, size, depth, entry.Depth);
                depth = entry.Depth;
            }
            if (entry.Ground is { } item && (_millis < item.Start || _millis >= item.End))
                continue;
            if (entry.Cell < 0 || _hiddenFixtures.Contains(entry.Fixture) || entry.Covered && !UtilityVisible(entry.Uid) ||
                !entities.TryGetComponent(entry.Uid, out SpriteComponent? sprite))
                continue;
            var center = new Vector2(entry.Cell % Side + 0.5f, Side - 0.5f - entry.Cell / Side);
            var point = corner + (center + entry.Offset) * size;
            // At high zoom most of the 27×27 scene lies outside the panel. Keep a
            // conservative radius for rotated layers, offsets and multi-tile vehicles.
            var outside = Math.Max(Math.Max(-point.X, point.X - PixelSize.X), Math.Max(-point.Y, point.Y - PixelSize.Y));
            if (outside > size)
            {
                var bounds = sprites.GetLocalBounds((entry.Uid, sprite));
                var reach = bounds.Center.Length() + bounds.Size.Length() * 0.5f + sprite.Offset.Length();
                if (outside > size * reach + 2)
                    continue;
            }
            handle.DrawEntity(entry.Uid, point, scale, entry.Facing, sprite: sprite);
        }
        DrawFlashes(handle, corner, size, depth, int.MaxValue);
    }
}

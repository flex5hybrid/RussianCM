using Content.Client.CMU14.ZLevels.Core;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    private readonly List<Entity<SpriteComponent, TransformComponent>> _scenerySprites = new();
    private readonly List<Entity<SharedPointLightComponent, TransformComponent>> _sceneryLights = new();
    private List<Entity<MapGridComponent>> _sceneryGrids = new();

    internal readonly record struct CMUZSceneStamp(MapId Map, int Geometry, int Appearance, bool Static)
    {
        public static bool WithinDeepInterval(TimeSpan age)
            => age >= TimeSpan.Zero && age.TotalSeconds < 1d / 15d;

        public bool Fresh(int depth, bool adaptive, bool cacheScenery, bool sameTick, TimeSpan age)
        {
            if (age < TimeSpan.Zero)
                return false;

            // Native mode only coalesces repeated renders of inert scenery within one
            // simulation tick. Limit age even while paused for overlays driven by real time.
            if (!adaptive)
                return Static && cacheScenery && sameTick && age < TimeSpan.FromMilliseconds(50);

            if (depth < -1)
                return WithinDeepInterval(age);

            var hz = Static && cacheScenery ? 10 : 60;
            return age.TotalSeconds < 1d / hz;
        }
    }

    // Stop traversing as soon as the scenery cache cannot be used. The tree callback
    // can be invoked again for another grid, so keep a failed query failed.
    private struct SceneryQuery(List<Entity<SpriteComponent, TransformComponent>> sprites, MapId map, bool adaptive)
    {
        public bool Failed;

        public bool Collect(in ComponentTreeEntry<SpriteComponent> entry)
        {
            if (Failed)
                return false;

            if (!entry.Component.Visible || entry.Transform.MapID != map)
                return true;

            if (sprites.Count >= (adaptive ? 512 : 128) ||
                !adaptive && (!entry.Transform.Anchored || !entry.Component.IsInert))
            {
                Failed = true;
                return false;
            }

            sprites.Add((entry.Uid, entry.Component, entry.Transform));
            return true;
        }
    }

    private void AddLowerGrids(ref HashCode geometry, MapId id, Box2 bounds)
    {
        // The last drawn floor has no deeper aperture query. Check its grids here too.
        _sceneryGrids.Clear();
        _mapSystem.FindGridsIntersecting(id, bounds, ref _sceneryGrids, approx: true, includeMap: true);
        foreach (var grid in _sceneryGrids)
        {
            geometry.Add(grid.Owner);
            geometry.Add(grid.Comp.LastTileModifiedTick);
            geometry.Add(_transform.GetWorldMatrix(grid.Owner));
        }
    }

    private CMUZSceneStamp? CaptureLowerScene(EntityUid map, MapId id, Box2 bounds, CMUZVisibilityMask mask,
        bool adaptive)
    {
        var query = new SceneryQuery(_scenerySprites, id, adaptive);
        _scenerySprites.Clear();
        _entityManager.System<SpriteTreeSystem>().QueryAabb(ref query,
            static (ref SceneryQuery state, in ComponentTreeEntry<SpriteComponent> entry) => state.Collect(entry),
            id, bounds, approx: true);
        if (query.Failed)
        {
            _scenerySprites.Clear();
            return null;
        }

        var geometry = new HashCode();
        var appearance = new HashCode();
        var inert = true;
        geometry.Add(map);
        geometry.Add(bounds);
        for (var i = 0; i < mask.Bounds.Count; i++)
            geometry.Add(mask.Bounds[i]);
        AddLowerGrids(ref geometry, id, bounds);

        if (_entityManager.TryGetComponent<MapLightComponent>(map, out var ambient))
            appearance.Add(ambient.AmbientLightColor);

        _entityManager.System<LightTreeSystem>().QueryAabb(_sceneryLights, id, new Box2Rotated(bounds, Angle.Zero));
        foreach (var (uid, light, xform) in _sceneryLights)
        {
            if (!light.Enabled || light.ContainerOccluded)
                continue;
            inert &= xform.Anchored;
            appearance.Add(uid);
            appearance.Add(_transform.GetWorldPositionRotation(xform));
            appearance.Add(light.Color);
            appearance.Add(light.Radius);
            appearance.Add(light.Energy);
            appearance.Add(light.Offset);
            appearance.Add(light.CastShadows);
        }
        _sceneryLights.Clear();
        if (!inert && !adaptive)
        {
            _scenerySprites.Clear();
            return null;
        }

        foreach (var (uid, sprite, xform) in _scenerySprites)
        {
            inert &= xform.Anchored && sprite.IsInert;
            geometry.Add(uid);
            geometry.Add(_transform.GetWorldPositionRotation(xform));
            geometry.Add(sprite.Offset);
            geometry.Add(sprite.Rotation);
            geometry.Add(sprite.Scale);
            geometry.Add(sprite.DrawDepth);
            appearance.Add(sprite.Color);
            var layers = sprite.LayerData;
            for (var i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                if (!layer.Visible)
                    continue;
                appearance.Add(i);
                appearance.Add(layer.ActualState);
                appearance.Add(layer.Texture);
                appearance.Add(layer.Color);
                appearance.Add(layer.Offset);
                appearance.Add(layer.Scale);
                appearance.Add(layer.Rotation);
            }
        }
        _scenerySprites.Clear();

        return inert || adaptive
            ? new CMUZSceneStamp(id, geometry.ToHashCode(), appearance.ToHashCode(), inert)
            : null;
    }
}

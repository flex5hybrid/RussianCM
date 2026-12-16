using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    private readonly HashSet<Entity<SpriteComponent, TransformComponent>> _scenerySprites = new();
    private readonly HashSet<Entity<SharedPointLightComponent, TransformComponent>> _sceneryLights = new();
    private List<Entity<MapGridComponent>> _sceneryGrids = new();

    internal readonly record struct CMUZSceneStamp(MapId Map, int Geometry, int Appearance, bool Static)
    {
        public bool Fresh(int depth, bool adaptive, bool cacheScenery, bool sameTick, TimeSpan age)
        {
            if (age < TimeSpan.Zero)
                return false;

            // Native mode only coalesces repeated renders of inert scenery within one
            // simulation tick. Limit age even while paused for overlays driven by real time.
            if (!adaptive)
                return Static && cacheScenery && sameTick && age < TimeSpan.FromMilliseconds(50);

            var hz = Static && cacheScenery ? 10 : depth switch
            {
                -1 => 60,
                -2 => 30,
                -3 => 20,
                _ => 15,
            };
            return age.TotalSeconds < 1d / hz;
        }
    }

    private CMUZSceneStamp? CaptureLowerScene(EntityUid map, MapId id, Box2 bounds, CMUZVisibilityMask mask,
        bool adaptive)
    {
        var geometry = new HashCode();
        var appearance = new HashCode();
        var inert = true;
        geometry.Add(map);
        geometry.Add(bounds);
        foreach (var rect in mask.Bounds)
            geometry.Add(rect);

        // The last drawn floor has no deeper aperture query. Check its grids here too.
        _sceneryGrids.Clear();
        _mapSystem.FindGridsIntersecting(id, bounds, ref _sceneryGrids, approx: true, includeMap: true);
        foreach (var grid in _sceneryGrids)
        {
            geometry.Add(grid.Owner);
            geometry.Add(grid.Comp.LastTileModifiedTick);
            geometry.Add(_transform.GetWorldMatrix(grid.Owner));
        }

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
            return null;

        // Check membership and motion even inside a refresh interval. Entering the view,
        // changing a sprite layer or moving an object cannot wait for the next scheduled frame.
        _entityManager.System<SpriteTreeSystem>().QueryAabb(_scenerySprites, id, bounds, approx: true);
        // A second CPU walk over dense crowds can cost more than the saved world draw.
        if (_scenerySprites.Count > (adaptive ? 512 : 128))
        {
            _scenerySprites.Clear();
            return null;
        }

        foreach (var (uid, sprite, xform) in _scenerySprites)
        {
            if (!sprite.Visible || xform.MapID != id)
                continue;
            inert &= xform.Anchored && sprite.IsInert;
            if (!inert && !adaptive)
                break;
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

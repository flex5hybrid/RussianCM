using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Shared.Enums;

namespace Content.Client.Decals.Overlays;

public sealed partial class DecalPlacementOverlay : Overlay
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    private readonly DecalPlacementSystem _placement;
    private readonly SharedMapSystem _maps;
    private readonly SharedTransformSystem _transform;
    private readonly SpriteSystem _sprite;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    public DecalPlacementOverlay(DecalPlacementSystem placement, SharedMapSystem maps, SharedTransformSystem transform, SpriteSystem sprite)
    {
        IoCManager.InjectDependencies(this);
        _placement = placement;
        _maps = maps;
        _transform = transform;
        _sprite = sprite;
        ZIndex = 1000;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var (decal, snap, rotation, color) = _placement.GetActiveDecal();

        if (decal == null)
            return;

        var mouseScreenPos = _inputManager.MouseScreenPosition;
        var mousePos = _eyeManager.PixelToMap(mouseScreenPos);

        if (mousePos.MapId != args.MapId)
            return;

        // No map support for decals
        if (!_maps.TryFindGridAt(mousePos, out var gridUid, out var grid))
        {
            return;
        }

        var worldMatrix = _transform.GetWorldMatrix(gridUid);
        var invMatrix = _transform.GetInvWorldMatrix(gridUid);

        var handle = args.WorldHandle;
        handle.SetTransform(worldMatrix);

        var localPos = Vector2.Transform(mousePos.Position, invMatrix);

        if (snap)
        {
            localPos = localPos.Floored() + grid.TileSizeHalfVector;
        }

        // CMU14 start: preview the decal at its real size, the same way DecalOverlay draws a placed one
        // (texture size at 32 px per tile, origin half a tile below the cursor, rotated about its centre),
        // with an outline of its footprint, instead of squashing every decal into one tile.
        var texture = _sprite.Frame0(decal.Sprite);
        var origin = localPos - grid.TileSizeHalfVector;
        var aabb = Box2.FromDimensions(origin, texture.Size / (float) EyeManager.PixelsPerMeter);
        var box = new Box2Rotated(aabb, rotation, aabb.Center);

        handle.DrawTextureRect(texture, box, color);
        handle.DrawRect(box, Color.White.WithAlpha(0.6f), false);
        // CMU14 end
        handle.SetTransform(Matrix3x2.Identity);
    }
}

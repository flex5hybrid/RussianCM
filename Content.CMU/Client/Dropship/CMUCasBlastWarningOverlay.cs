using System.Numerics;
using Content.Shared._RMC14.Dropship.Weapon;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Client.CMU14.Dropship;

public sealed class CMUCasBlastWarningSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    public override void Initialize() => _overlays.AddOverlay(new CMUCasBlastWarningOverlay(EntityManager));
    public override void Shutdown() => _overlays.RemoveOverlay<CMUCasBlastWarningOverlay>();
}

public sealed class CMUCasBlastWarningOverlay(IEntityManager entities) : Overlay
{
    private static readonly Color Edge = Color.FromHex("#523825");
    private static readonly Color Amber = Color.FromHex("#F2B663");

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    protected override void Draw(in OverlayDrawArgs args)
    {
        var transforms = entities.System<SharedTransformSystem>();
        var footprints = entities.EntityQueryEnumerator<CMUCasFootprintComponent, TransformComponent>();
        while (footprints.MoveNext(out _, out var footprint, out var position))
        {
            if (position.MapID == args.MapId)
                DrawCorners(args.WorldHandle, transforms.GetWorldPosition(position), footprint.TileRadius);
        }

        var warnings = entities.EntityQueryEnumerator<CMUCasBlastWarningComponent, TransformComponent>();
        while (warnings.MoveNext(out _, out var warning, out var transform))
        {
            if (transform.MapID != args.MapId || warning.Radius <= 0)
                continue;
            args.WorldHandle.DrawCircle(transforms.GetWorldPosition(transform), warning.Radius,
                new Color(1f, 0.55f, 0.2f, 0.82f), filled: false);
        }
    }

    // Coordinates are in native 32 px tiles. The strokes stay the same width on a 1x1 or 3x3 warning.
    private static void DrawCorners(DrawingHandleWorld handle, Vector2 center, int radius)
    {
        const float pixel = 1f / 32;
        var extent = radius + 0.5f - pixel;
        for (var x = -1; x <= 1; x += 2)
        for (var y = -1; y <= 1; y += 2)
        {
            var corner = center + new Vector2(x, y) * extent;
            var inward = new Vector2(-x, -y) * pixel;
            Stroke(corner, inward, 8, 3, Edge);
            Stroke(corner + inward, inward, 6, 1, Amber);
        }

        void Stroke(Vector2 start, Vector2 step, int length, int width, Color color)
        {
            Bar(start, start + step * new Vector2(length, width), color);
            Bar(start, start + step * new Vector2(width, length), color);
        }

        void Bar(Vector2 a, Vector2 b, Color color) =>
            handle.DrawRect(new Box2(Vector2.Min(a, b), Vector2.Max(a, b)), color);
    }
}

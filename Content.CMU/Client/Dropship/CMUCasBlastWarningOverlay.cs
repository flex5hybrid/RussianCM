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
    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    protected override void Draw(in OverlayDrawArgs args)
    {
        var transforms = entities.System<SharedTransformSystem>();
        var warnings = entities.EntityQueryEnumerator<CMUCasBlastWarningComponent, TransformComponent>();
        while (warnings.MoveNext(out _, out var warning, out var transform))
        {
            if (transform.MapID != args.MapId || warning.Radius <= 0)
                continue;
            args.WorldHandle.DrawCircle(transforms.GetWorldPosition(transform), warning.Radius,
                new Color(1f, 0.55f, 0.2f, 0.82f), filled: false);
        }
    }
}

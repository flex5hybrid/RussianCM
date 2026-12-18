using System.Numerics;
using Content.Client._RMC14.Vehicle;
using Content.Shared._RMC14.Vehicle;
using Content.Shared._RMC14.Weapons.Ranged.Overheat;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Vehicle;

public sealed partial class CMUHumveeHeatSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    public override void Initialize() => _overlays.AddOverlay(new CMUHumveeHeatOverlay(EntityManager));
    public override void Shutdown() => _overlays.RemoveOverlay<CMUHumveeHeatOverlay>();
}

public sealed class CMUHumveeHeatOverlay(IEntityManager entities) : Overlay
{
    private const float Pixel = 1f / EyeManager.PixelsPerMeter;
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private readonly VehicleTurretVisualSystem _turrets = entities.System<VehicleTurretVisualSystem>();
    private readonly SharedTransformSystem _transform = entities.System<SharedTransformSystem>();

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var up = (-(args.Viewport.Eye?.Rotation ?? Angle.Zero)).RotateVec(Vector2.UnitY);
        var query = entities.EntityQueryEnumerator<OverheatComponent, VehicleTurretComponent>();
        while (query.MoveNext(out var uid, out var heat, out var turret))
        {
            if (!heat.OverHeated || turret.OverlayState != "humveecannon_0" ||
                !_turrets.TryGetRenderedPose(uid, out var pivot, out var rotation))
                continue;

            var origin = _transform.ToMapCoordinates(pivot);
            if (origin.MapId != args.MapId || !args.WorldAABB.Enlarged(2).Contains(origin.Position))
                continue;

            // The last seven pixels of the barrel sit 21–28 pixels from the sprite pivot.
            var forward = rotation.ToWorldVec() * Pixel;
            var tip = origin.Position + forward * 27;
            var seconds = (float) (_timing.CurTime - heat.OverHeatedAt).TotalSeconds;
            var fade = Math.Clamp((float) heat.EmergencyCooldownDelay.TotalSeconds - seconds, 0f, 1f);
            handle.DrawCircle(tip - forward * 3, 4 * Pixel, new Color(1f, 0.26f, 0.06f, 0.24f * fade));
            handle.DrawLine(tip - forward * 6, tip, new Color(1f, 0.5f, 0.12f, 0.9f * fade));
            for (var i = 0; i < 3; i++)
            {
                var age = seconds * 1.2f - i / 3f;
                if (age < 0)
                    continue;
                age %= 1f;
                var drift = new Vector2(up.Y, -up.X) * MathF.Sin(5 * age + i) * 2;
                var puff = tip + (up * 12 + drift) * (Pixel * age);
                handle.DrawCircle(puff, (1.2f + 2 * age) * Pixel, new Color(0.8f, 0.8f, 0.8f, 0.55f * (1 - age) * fade));
            }
        }
    }
}

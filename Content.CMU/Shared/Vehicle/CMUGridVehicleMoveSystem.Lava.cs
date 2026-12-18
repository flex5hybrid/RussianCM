using Content.Shared.CMU14.CharonsCrucible;
using Content.Shared.Vehicle.Components;

namespace Content.Shared.Vehicle;

public sealed partial class GridVehicleMoverSystem
{
    [Dependency] private CMUInLavaSystem _cmuLava = default!;

    /// <summary>Drags a vehicle down while it drives through uncovered lava, the heavier the less.</summary>
    private void CMULavaSlowdown(EntityUid uid, GridVehicleMoverComponent mover, float frameTime)
    {
        if (HasComp<CMULavaProtectionComponent>(uid) ||
            !_cmuLava.TryGetLavaUnder(uid, out var lava, out _) ||
            !lava.VehicleSpeedFactors.TryGetValue(mover.WeightClass, out var factor) ||
            factor >= 1f)
        {
            return;
        }

        mover.CurrentSpeed *= MathF.Pow(factor, frameTime);
    }
}

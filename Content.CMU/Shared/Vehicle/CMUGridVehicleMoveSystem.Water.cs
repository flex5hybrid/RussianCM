using System;
using Content.Shared.Vehicle.Components;

namespace Content.Shared.Vehicle;

public sealed partial class GridVehicleMoverSystem
{
    private static GridVehicleMotionSimulator.DriveProfile CMUApplyWaterSpeedCap(
        GridVehicleMoverComponent mover,
        GridVehicleMotionSimulator.DriveProfile profile,
        float waterFactor)
    {
        var waterProfile = profile with
        {
            MaxSpeed = profile.MaxSpeed * waterFactor,
            MaxReverseSpeed = profile.MaxReverseSpeed * waterFactor,
        };

        // A vehicle can enter water at road speed even with the throttle released.
        mover.CurrentSpeed = Math.Clamp(mover.CurrentSpeed, -waterProfile.MaxReverseSpeed, waterProfile.MaxSpeed);
        return waterProfile;
    }
}

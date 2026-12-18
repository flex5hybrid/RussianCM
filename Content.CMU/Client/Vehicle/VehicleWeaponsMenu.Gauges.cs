using System;
using Content.Shared.CMU14.Vehicle;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.Client._RMC14.Vehicle.Ui;

public sealed partial class VehicleWeaponsMenu
{
    private NetEntity? _vehicle;
    private float? _fuelFraction;
    private VehicleMovementStateList? _gear;

    private void UpdateVehicleGauges()
    {
        _entManager.TryGetEntity(_vehicle, out var uid);
        float? fraction = null;
        if (_entManager.TryGetComponent<VehiclePowerSourceTankComponent>(uid, out var tank) && tank.MaxFuel > 0)
            fraction = Math.Clamp(tank.Fuel / tank.MaxFuel, 0f, 1f);

        FuelTextLabel.Visible = FuelBar.Visible = fraction.HasValue;
        if (fraction != _fuelFraction && fraction is { } level)
        {
            FuelBar.Value = level;
            var display = level <= 0 ? "EMPTY" : MathF.Round(level * 100f).ToString();
            FuelTextLabel.Text = Loc.GetString("rmc-vehicle-weapons-ui-fuel-plain", ("fuel_level", display));
        }
        _fuelFraction = fraction;

        var gear = _entManager.TryGetComponent<VehicleMovementModeComponent>(uid, out var mode)
            ? mode.MoveMode : (VehicleMovementStateList?) null;
        GearTextLabel.Visible = gear.HasValue;
        if (gear != _gear && gear is { } selected)
            GearTextLabel.Text = Loc.GetString("rmc-vehicle-weapons-ui-gear-shift", ("gear_level", (int) selected + 1));
        _gear = gear;
    }
}

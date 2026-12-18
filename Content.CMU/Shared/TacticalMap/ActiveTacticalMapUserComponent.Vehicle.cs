namespace Content.Shared._RMC14.TacticalMap;

public sealed partial class ActiveTacticalMapUserComponent
{
    public override bool SendOnlyToOwner => true;

    [AutoNetworkedField]
    public int? VehicleId;

    [AutoNetworkedField]
    public TacticalMapBlip? VehicleBlip;
}

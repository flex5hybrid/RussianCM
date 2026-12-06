namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe.Shipment;

/// <summary>
/// On an unclaimed shipment leader body: when a mind arrives it is promoted to an Early Warning Joe, or, when
/// seated members already took the shipment's promotions, becomes a hijacked Joe.
/// </summary>
[RegisterComponent, Access(typeof(WorkingJoesShipmentRuleSystem))]
public sealed partial class CMUPendingEWJoeComponent : Component
{
    /// <summary>The level the Early Warning Joe starts at, copied from the shipment rule.</summary>
    [DataField]
    public int StartingLevel = 2;

    /// <summary>False when the shipment already has its Early Warning Joes: the body stays a hijacked Joe.</summary>
    [DataField]
    public bool Promote = true;
}

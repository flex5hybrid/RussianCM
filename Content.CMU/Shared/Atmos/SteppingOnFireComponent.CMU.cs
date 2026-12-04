namespace Content.Shared._RMC14.Atmos;

public sealed partial class SteppingOnFireComponent
{
    /// <summary>Applies to standing burn ticks until the target leaves all tile fire.</summary>
    [DataField]
    public float StandingDamageScale = 1f;
}

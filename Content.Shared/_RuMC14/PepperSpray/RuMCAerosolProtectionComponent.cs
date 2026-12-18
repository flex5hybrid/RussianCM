namespace Content.Shared._RuMC14.PepperSpray;

/// <summary>Coverage against the eye and airway effects of irritant aerosols.</summary>
[RegisterComponent]
public sealed partial class RuMCAerosolProtectionComponent : Component
{
    [DataField]
    public bool Eyes;

    [DataField]
    public bool Airways;

    [DataField]
    public bool RequiresFilter;
}

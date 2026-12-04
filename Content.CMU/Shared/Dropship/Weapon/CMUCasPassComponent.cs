namespace Content.Shared._RMC14.Dropship.Weapon;

[RegisterComponent]
public sealed partial class CMUCasPassComponent : Component
{
    [DataField] public TimeSpan ReadyAt;
}

[RegisterComponent]
public sealed partial class CMUCommittedCasMarkComponent : Component;

[RegisterComponent]
public sealed partial class CMUAircraftFlareComponent : Component;

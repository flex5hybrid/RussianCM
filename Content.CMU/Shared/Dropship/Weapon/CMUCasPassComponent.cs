using Robust.Shared.GameStates;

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

/// <summary>Presentation-only CAS entities are omitted from the ground context menu.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUCasVisualEffectComponent : Component;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUCasFootprintComponent : Component
{
    [DataField, AutoNetworkedField] public int TileRadius;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUCasBlastWarningComponent : Component
{
    [DataField, AutoNetworkedField] public float Radius;
}

/// <summary>The same ground report may be copied to several rounds and RTO markers.</summary>
[RegisterComponent]
public sealed partial class CMUCasReportReferenceComponent : Component
{
    [DataField] public int ReportId;
}

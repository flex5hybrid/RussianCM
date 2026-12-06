using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Insurgency;

[RegisterComponent]
public sealed partial class CMUInsurgencyDoorRepairRuleComponent : Component
{
    [DataField(required: true)] public ComponentRegistry DoorRepairComponents = new();
}

[RegisterComponent]
public sealed partial class CMUInsurgencyDoorComponent : Component
{
    // Only undo the components supplied by this game rule when it ends.
    [DataField] public List<string> Granted = new();
    [DataField] public EntityCoordinates Site;
    [DataField] public Angle Rotation;
}

[RegisterComponent]
public sealed partial class CMUInsurgencyDoorFrameComponent : Component
{
    [DataField] public EntProtoId? DoorPrototype;
    [DataField] public string DoorName = string.Empty;
    [DataField] public string DoorDescription = string.Empty;
    [DataField] public ComponentRegistry DoorSettings = new();
    [DataField] public bool WasOpen;
    [DataField] public EntityCoordinates Site;
    [DataField] public int SheetsRequired = 20;
    [DataField] public TimeSpan RebuildTime = TimeSpan.FromSeconds(90);
    [DataField] public bool Plated;
}

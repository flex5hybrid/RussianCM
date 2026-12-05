using Content.Shared._RMC14.Medical.Surgery.Tools;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Medical.Treatment.Surgery;

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUFixOVeinComponent : Component, ICMSurgeryToolComponent
{
    public LocId ToolName => "cmu-surgery-tool-fix-o-vein";
}

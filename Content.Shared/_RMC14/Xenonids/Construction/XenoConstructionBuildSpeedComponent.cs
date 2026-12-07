using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Xenonids.Construction;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]

public sealed partial class XenoConstructionBuildSpeedComponent : Component
{
    [DataField, AutoNetworkedField]
    public float BuildTimeMult = 1;

    /// <summary>
    /// Extra build time multiplier applied when the target tile is covered by a roof.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float RoofedBuildTimeMult = 1;
}

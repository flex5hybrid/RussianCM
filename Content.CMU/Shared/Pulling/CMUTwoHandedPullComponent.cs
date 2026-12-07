using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Pulling;

/// <summary>
/// Lets this entity drag a mob with both hands when it starts the pull with a second hand free.
/// Both hands are blocked by virtual items and the pull is faster than a one-handed one.
/// Releasing either hand drops back to a one-handed pull.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(CMUTwoHandedPullSystem))]
public sealed partial class CMUTwoHandedPullComponent : Component
{
    /// <summary>
    /// Walk speed multiplier applied on top of the usual pull slowdowns while dragging with both hands.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float WalkSpeedModifier = 1.2f;

    /// <summary>
    /// Sprint speed multiplier applied on top of the usual pull slowdowns while dragging with both hands.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float SprintSpeedModifier = 1.2f;

    /// <summary>
    /// Whether the current pull is using both hands.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Active;
}

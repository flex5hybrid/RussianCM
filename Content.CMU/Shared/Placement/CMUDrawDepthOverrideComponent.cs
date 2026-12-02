using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Placement;

/// <summary>
///     Forces this entity's sprite to draw at <see cref="DrawDepth"/> instead of its prototype's depth.
///     Added by the spawn panel's draw depth option so mappers can layer an entity above or below another;
///     saved with the map like any other component.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CMUDrawDepthOverrideComponent : Component
{
    /// <summary>A <see cref="Content.Shared.DrawDepth.DrawDepth"/> value.</summary>
    [DataField(required: true), AutoNetworkedField]
    public int DrawDepth;
}

/// <summary>
///     Sent by a client when the spawn panel's draw depth option changes. Null means use each prototype's own depth.
/// </summary>
[Serializable, NetSerializable]
public sealed class CMUSetPlacementDrawDepthEvent(int? drawDepth) : EntityEventArgs
{
    public readonly int? DrawDepth = drawDepth;
}

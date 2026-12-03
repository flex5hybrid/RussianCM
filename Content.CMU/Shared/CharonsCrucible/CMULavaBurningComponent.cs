using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
/// An item lying in lava. It's too hot to pick up and is destroyed at <see cref="BurnsAt"/>, the way acid melts
/// items; taken off the lava first (pushed, thrown, a catwalk laid over it) it survives.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CMULavaBurningComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan BurnsAt;

    /// <summary>The flames drawn on the item.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Effect;
}

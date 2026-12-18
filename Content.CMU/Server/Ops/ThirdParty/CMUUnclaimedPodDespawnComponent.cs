using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
/// A survivor-scaled ghost role waking in a hypersleep pod (the HIG aboard the LBV Vigilance). Until someone takes the
/// body, it is deleted while still in its pod at <see cref="DespawnAt"/>, or when one of <see cref="Dropships"/> takes off.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(CMUUnclaimedPodDespawnSystem))]
public sealed partial class CMUUnclaimedPodDespawnComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan DespawnAt;

    /// <summary>Dropships docked on the body's ship when it spawned, with the map each sat on.</summary>
    [DataField]
    public Dictionary<EntityUid, EntityUid> Dropships = new();
}

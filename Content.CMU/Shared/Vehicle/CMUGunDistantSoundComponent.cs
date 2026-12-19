using Robust.Shared.Audio;

namespace Content.Shared.CMU14.Vehicle;

/// <summary>Near field ends at MinRange. Beyond it the client mixes this report or a muffled variant.</summary>
[RegisterComponent]
public sealed partial class CMUGunDistantSoundComponent : Component
{
    [DataField(required: true)]
    public SoundSpecifier Sound = default!;

    [DataField]
    public float MinRange = 10f;

    [DataField]
    public float MaxRange = 55f;

    /// <summary>
    /// The shortest time between two distant shots, each a sound sent to everyone in the ring. None by
    /// default, so a burst far off keeps the gun's own rate.
    /// </summary>
    [DataField]
    public TimeSpan MinInterval = TimeSpan.Zero;

    /// <summary>
    /// When the next distant shot may play.
    /// </summary>
    [ViewVariables]
    public TimeSpan NextShot;
}

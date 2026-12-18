using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     A survivor Working Joe ghost role. If nobody takes it before <see cref="ExpiresAt"/>, it despawns.
/// </summary>
[RegisterComponent]
public sealed partial class CMUSurvivorJoeSlotComponent : Component
{
    /// <summary>When the slot gives up on a player. Zero means the clock has not started.</summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan ExpiresAt;

    /// <summary>Message sent to the player who takes the slot, if any.</summary>
    [DataField]
    public LocId? Greeting;
}

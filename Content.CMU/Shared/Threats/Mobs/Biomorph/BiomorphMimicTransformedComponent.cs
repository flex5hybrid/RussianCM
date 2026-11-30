using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Threats.Mobs.Biomorph;

/// <summary>
///     Applied to the *polymorphed* humanoid entity while a mimic is currently
///     wearing this profile. The Polymorph system handles all the original-form
///     bookkeeping (PolymorphedEntityComponent restores entity on revert); this
///     component records which profile is active, when the disguise expires,
///     and when its next involuntary shake should happen.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class BiomorphMimicTransformedComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ExpiresAt;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextShakeAt;

    /// <summary>
    ///     Whether this disguise should skip its automatic expiry time.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool NeverExpires;

    [DataField, AutoNetworkedField]
    public BiomorphAssimilationProfile Profile = new();
}

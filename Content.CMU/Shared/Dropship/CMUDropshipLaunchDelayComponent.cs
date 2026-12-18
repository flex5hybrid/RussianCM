using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Dropship;

/// <summary>
///     On a dropship navigation console: its own pre-flight fuelling time from round start, in place of the server's
///     dropship initial delay (the Lasalle Remedy can leave the Vigilance ten minutes in).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUDropshipLaunchDelayComponent : Component
{
    [DataField(required: true)]
    public TimeSpan Delay;
}

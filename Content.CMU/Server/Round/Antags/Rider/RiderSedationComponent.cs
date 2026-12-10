namespace Content.Server.CMU14.Round.Antags.Rider;

/// <summary>
/// Tracks victim feedback and sleep ownership on the parasite's timed status effect.
/// </summary>
[RegisterComponent, Access(typeof(RiderSystem))]
public sealed partial class RiderSedationComponent : Component
{
    [DataField]
    public bool WakeOnRemoval;
}

using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.CrawlState;

[RegisterComponent, NetworkedComponent]
[Access(typeof(SharedCrawlWhileCritSystem))]
public sealed partial class CrawlWhileCritComponent : Component
{
    /// <summary>
    /// How far from the crit threshold to the dead threshold the mob can still crawl, from 0 to 1.
    /// At 0.5 crawling stops once damage reaches halfway between crit and dead.
    /// </summary>
    [DataField]
    public float CrawlCutoffFraction = 0.5f;

    [DataField]
    public TimeSpan ActivationDelay = TimeSpan.FromSeconds(5);

    [DataField]
    public float WalkSpeedModifier = 0.15f;

    [DataField]
    public float SprintSpeedModifier = 0.15f;
}

using Robust.Shared.Map;

namespace Content.Shared.CMU14.Xenomorphs.Construction;

[ByRefEvent]
public record struct ResinLadderPlacementEvent(EntityUid Builder, EntityCoordinates Coordinates)
{
    public string? Refusal;
}

namespace Content.Server.NPC.Events;

/// <summary>
///     CMU14: raised on an NPC whose path ran through a door it could neither open nor pry (powered and locked,
///     bolted, welded...). The pathfinder can't tell such doors apart, so listeners can stop routing through doors
///     for a while instead of replanning into the same one.
/// </summary>
[ByRefEvent]
public readonly record struct CMUNpcDoorRefusedEvent(EntityUid Door);

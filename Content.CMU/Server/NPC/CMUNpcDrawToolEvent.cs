namespace Content.Server.NPC.Events;

/// <summary>
///     CMU14: raised on an NPC right before it uses a tool it carries (a crowbar on a door, say), so listeners can
///     take the tool out of a pocket, belt or pack and into a hand first, the way a player would.
/// </summary>
[ByRefEvent]
public readonly record struct CMUNpcDrawToolEvent(EntityUid Tool);

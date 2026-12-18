using Content.Shared.CMU14.Threats;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
///     Raised broadcast after a roundstart survivor party (<see cref="ThirdPartyPrototype.AnnounceAsSurvivors"/>)
///     finishes spawning its members.
/// </summary>
[ByRefEvent]
public readonly record struct CMUSurvivorPartySpawnedEvent(ThirdPartyPrototype Party, List<EntityUid> Survivors);

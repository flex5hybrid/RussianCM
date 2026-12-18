using Content.Shared._RMC14.Dropship;
using Content.Shared.CMU14.Dropship;
using Content.Shared.CMU14.Round;

namespace Content.Server._RMC14.Dropship;

/// <summary>
///     Recall-only home pads (<see cref="CMUDropshipRecallOnlyDestinationComponent"/>) never show on a navigation
///     console and refuse any pilot: the dropship flies there only when the ship recalls it. Navigation consoles with
///     <see cref="CMUDropshipOwnDestinationsOnlyComponent"/> list and fly to only their own faction's pads.
/// </summary>
public sealed partial class DropshipSystem
{
    public bool IsRecallOnlyDestination(EntityUid destination)
    {
        return HasComp<CMUDropshipRecallOnlyDestinationComponent>(destination);
    }

    /// <summary>Whether an own-pads-only <paramref name="computer"/> may not use <paramref name="destination"/>.</summary>
    public bool IsForeignDestination(EntityUid computer, DropshipDestinationComponent destination)
    {
        if (!HasComp<CMUDropshipOwnDestinationsOnlyComponent>(computer))
            return false;

        if (!TryComp(computer, out WhitelistedShuttleComponent? whitelist) || string.IsNullOrEmpty(whitelist.Faction))
            return true;

        return !string.Equals(destination.FactionController, whitelist.Faction, StringComparison.OrdinalIgnoreCase);
    }
}

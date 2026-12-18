using Content.Shared._RMC14.Commendations;

namespace Content.Client._RMC14.Commendations;

public sealed partial class CommendationsManager
{
    // The service archive reads the same two local lists as the full commendation windows.
    internal event Action? ArchiveUpdated;

    internal IReadOnlyList<Commendation> Archive(bool received) =>
        received ? _commendationsReceived : _commendationsGiven;
}

using Content.Server.CMU14.Round.Nightmare;
using Content.Server.GameTicking;
using Content.Shared.CMU14.Threats;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
///     The survivor party an admin forced with <c>forcenightmare</c>'s bracket: it replaces the rolled round-start
///     survivors whatever the player count, so a bracket's scaled spawns (the Charon's Crucible HIG) can be tested.
/// </summary>
public sealed partial class ThirdPartySystem
{
    [Dependency] private CMUForcedNightmareSystem _forcedNightmare = default!;

    private void InitializeForcedNightmare()
    {
        SubscribeLocalEvent<RulePlayerJobsAssignedEvent>(OnForcedNightmareJobsAssigned);
    }

    /// <summary>Swaps the rolled round-start survivors in <paramref name="parties"/> for the forced party.</summary>
    private void ApplyForcedSurvivorParty(List<ThirdPartyPrototype> parties)
    {
        if (!_forcedNightmare.TryTakeForcedSurvivorParty(out var forcedId))
            return;

        if (!_prototypeManager.TryIndex(forcedId, out var forced))
        {
            _sawmill.Error($"[ThirdPartySystem] Forced survivor party {forcedId} does not exist.");
            return;
        }

        var removed = parties.RemoveAll(party => party.RoundStart && party.AnnounceAsSurvivors);
        parties.Insert(0, forced);
        _sawmill.Info($"[ThirdPartySystem] Forced survivor party {forced.ID} replaces {removed} rolled survivor part{(removed == 1 ? "y" : "ies")}.");
    }

    /// <summary>
    ///     A round with no threat and no preset schedule never starts the third-party queue: spawn the forced party
    ///     on its own once jobs are handed out.
    /// </summary>
    private void OnForcedNightmareJobsAssigned(RulePlayerJobsAssignedEvent ev)
    {
        if (!_forcedNightmare.TryTakeForcedSurvivorParty(out var forcedId) ||
            !_prototypeManager.TryIndex(forcedId, out var forced) ||
            !_prototypeManager.TryIndex(forced.PartySpawn, out var spawn))
        {
            return;
        }

        if (_automaticForces.ContainsKey(forced.ID))
            return;

        _automaticForces.Add(forced.ID, 0);
        _sawmill.Info($"[ThirdPartySystem] Spawning forced survivor party {forced.ID} outside the third-party queue.");
        try
        {
            SpawnThirdPartyNow(forced, spawn, true, null, null);
        }
        catch (Exception ex)
        {
            _sawmill.Error($"[ThirdPartySystem] Exception spawning forced survivor party ({forced.ID}): {ex}");
        }
    }
}

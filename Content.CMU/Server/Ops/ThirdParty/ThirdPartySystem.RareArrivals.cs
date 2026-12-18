using Content.Server.GameTicking;
using Content.Shared.CMU14.Threats;

namespace Content.Server.CMU14.Ops.ThirdParty;

public sealed partial class ThirdPartySystem
{
    [Dependency] private GameTicker _gameTicker = default!;

    /// <summary>Rare parties queued for a later arrival: the force waiting for players and when it is released.</summary>
    private readonly List<(ThirdPartyPrototype Party, uint Force, TimeSpan Arrival)> _rareArrivals = new();

    /// <summary>
    ///     Brings in the planet's rare parties that rolled in this round: at once if they arrive at round start,
    ///     otherwise queued until the round clock reaches their arrival.
    /// </summary>
    private void StartRareArrivals()
    {
        foreach (var (party, arrival) in _auRoundSystem.RareThirdPartyArrivals)
        {
            if (_automaticForces.ContainsKey(party.ID) ||
                !_prototypeManager.TryIndex(party.PartySpawn, out var spawn))
            {
                continue;
            }

            if (arrival <= TimeSpan.Zero)
            {
                _automaticForces.Add(party.ID, 0);
                try
                {
                    SpawnThirdPartyNow(party, spawn, true, null, null);
                }
                catch (Exception ex)
                {
                    _sawmill.Error($"[ThirdPartySystem] Exception spawning rare third party ({party.ID}): {ex}");
                }

                continue;
            }

            var force = QueueThirdParty(party, spawn, false, null, false);
            _automaticForces.Add(party.ID, force);
            _rareArrivals.Add((party, force, arrival));
        }
    }

    private void UpdateRareArrivals()
    {
        if (_rareArrivals.Count == 0)
            return;

        var now = _gameTicker.RoundDuration();
        for (var i = _rareArrivals.Count - 1; i >= 0; i--)
        {
            var (party, force, arrival) = _rareArrivals[i];
            if (now < arrival)
                continue;

            _rareArrivals.RemoveAt(i);
            _forceInterest.SetReady(force);
            if (!string.IsNullOrWhiteSpace(party.AnnounceInbound))
                _apollo.AnnounceColony(LocalizeAnnouncement(party.AnnounceInbound), string.Empty, null,
                    color: Color.DarkOrange, scramble: false);
        }
    }
}

using System.Linq;
using Content.Shared.CMU14.Threats;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Round;

public sealed partial class AuRoundSystem
{
    /// <summary>Planet rare parties that rolled in for this Distress Signal round, with their arrival time.</summary>
    public IReadOnlyList<(ThirdPartyPrototype Party, TimeSpan Arrival)> RareThirdPartyArrivals =>
        _state.RareThirdPartyArrivals;

    /// <summary>
    ///     Rolls the selected planet's rare parties. Each must be allowed this round (the same checks as the
    ///     planet's other parties) and not already on the roster.
    /// </summary>
    private void RollRareThirdPartyArrivals(
        IReadOnlyCollection<ThirdPartyPrototype> allowed,
        IReadOnlyCollection<ThirdPartyPrototype> selected)
    {
        _state.RareThirdPartyArrivals.Clear();
        if (_selectedPlanet is not { } planet)
            return;

        foreach (var rare in planet.RareThirdParties)
        {
            if (!_prototypeManager.TryIndex(rare.Party, out ThirdPartyPrototype? party) ||
                !allowed.Contains(party) ||
                selected.Contains(party) ||
                rare.Arrivals.Count == 0 ||
                !_random.Prob(Math.Clamp(rare.Chance, 0f, 1f)))
            {
                continue;
            }

            var arrival = _random.Pick(rare.Arrivals);
            _state.RareThirdPartyArrivals.Add((party, arrival));
            _sawmill.Info($"[AuRoundSystem] Rare third party {party.ID} rolled in, arriving at {arrival}.");
        }
    }
}

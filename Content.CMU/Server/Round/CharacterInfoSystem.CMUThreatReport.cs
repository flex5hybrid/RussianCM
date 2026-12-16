using System.Linq;
using Robust.Shared.Random;
using Robust.Shared.Prototypes;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.util;

namespace Content.Server.CharacterInfo;

public sealed partial class CharacterInfoSystem
{
    private string PreliminaryThreatReport(LorePrimerPrototype primer, string line)
    {
        // Leave unknown and generic hints intact. Only a positive identification can be wrong.
        if (primer.KnowledgeLevels![line] < 3)
            return line;

        if (_random.Prob(0.05f) && _auRound.GetSelectedPlanet() is { } planet)
        {
            var alternatives = new List<string>();
            foreach (var id in planet.AllowedThreats)
            {
                if (!_prototypes.TryIndex(id, out ThreatPrototype? threat) ||
                    threat.LorePrimer is not { } otherId ||
                    !_prototypes.TryIndex(otherId, out LorePrimerPrototype? other) ||
                    other.ID == primer.ID || other.KnowledgeLevels == null)
                    continue;

                foreach (var (report, level) in other.KnowledgeLevels)
                {
                    if (level >= 3 && !string.IsNullOrWhiteSpace(report) && report != line)
                        alternatives.Add(report);
                }
            }

            if (alternatives.Count > 0)
                line = _random.Pick(alternatives.Distinct().ToList());
        }

        return Loc.GetString("cmu-distress-preliminary-report", ("report", line));
    }
}

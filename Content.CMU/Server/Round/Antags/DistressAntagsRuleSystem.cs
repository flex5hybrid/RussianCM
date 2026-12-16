using System.Collections.Generic;
using Content.Server.GameTicking.Rules;
using Content.Server.GameTicking.Rules.Components;
using Content.Shared.GameTicking.Components;
using Robust.Shared.IoC;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Round.Antags;

public sealed partial class DistressAntagsRuleSystem : GameRuleSystem<DistressAntagsRuleComponent>
{
    [Dependency] private IRobustRandom _random = default!;

    // Distress Signal has no random secondary antagonists. Other presets supply their own table.
    public static readonly Dictionary<string, float> AntagRulePrototypes = new();

    protected override void Added(EntityUid uid, DistressAntagsRuleComponent component, GameRuleComponent gameRule, GameRuleAddedEvent args)
    {
        base.Added(uid, component, gameRule, args);

        // a preset with its own table in YAML (e.g. FoFAntags) rolls that instead of the Distress Signal one
        if (component.Rules is { } rules)
        {
            foreach (var (rule, chance) in rules)
            {
                if (_random.Prob(chance))
                    GameTicker.AddGameRule(rule.Id);
            }

            return;
        }

        foreach (var (antag, chance) in AntagRulePrototypes)
        {
            if (_random.Prob(chance))
                GameTicker.AddGameRule(antag);
        }
    }
}

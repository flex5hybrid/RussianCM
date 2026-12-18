using System.Linq;
using Content.Shared.Chemistry.Components;

namespace Content.Shared.Chemistry.Reaction;

public sealed partial class ChemicalReactionSystem
{
    public static bool SupportsMixer(ReactionPrototype reaction, ReactionMixerComponent? mixer)
    {
        if (reaction.MixingCategories == null)
            return true;

        if (mixer == null)
            return false;

        foreach (var category in reaction.MixingCategories)
        {
            if (!mixer.ReactionTypes.Contains(category))
                return false;
        }

        return true;
    }

    /// <summary>Checks the reaction cache against a proposed solution without applying any reaction effects.</summary>
    public bool HasSideReaction(ReactionPrototype program, Solution solution, float temperature, ReactionMixerComponent? mixer)
    {
        if (HasCompetingReaction(program, solution, temperature, mixer, beforeProgram: true))
            return true;

        if (!HasReactantQuantities(solution, program, out var units))
            return false;

        // Catalysts and excess inputs survive the reaction. Consumed inputs cannot react with future products.
        var products = solution.Clone();
        foreach (var (id, reactant) in program.Reactants)
        {
            if (!reactant.Catalyst)
                products.RemoveReagent(id, reactant.Amount * units, ignoreReagentData: true);
        }
        foreach (var (id, amount) in program.Products)
            products.AddReagent(id, amount * units);

        return HasCompetingReaction(program, products, temperature, mixer, beforeProgram: false);
    }

    private bool HasCompetingReaction(ReactionPrototype program, Solution solution, float temperature,
        ReactionMixerComponent? mixer, bool beforeProgram)
    {
        foreach (var quantity in solution.Contents)
        {
            if (!_reactionsSingle.TryGetValue(quantity.Reagent.Prototype, out var candidates))
                continue;

            foreach (var candidate in candidates)
            {
                if (candidate.ID == program.ID || (beforeProgram && candidate.CompareTo(program) > 0) ||
                    temperature < candidate.MinimumTemperature ||
                    temperature > candidate.MaximumTemperature || !SupportsMixer(candidate, mixer) ||
                    !HasReactantQuantities(solution, candidate, out _))
                    continue;

                if (candidate.Products.Count == 0 || candidate.Products.Keys.Any(id => !program.Products.ContainsKey(id)))
                    return true;
            }
        }

        return false;
    }
}

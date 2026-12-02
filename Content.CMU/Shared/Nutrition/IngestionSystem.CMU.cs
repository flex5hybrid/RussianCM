using Content.Shared.CCVar;
using Content.Shared.Chemistry.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.Prototypes;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Shared.Nutrition.EntitySystems;

public sealed partial class IngestionSystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private INetConfigurationManager _netConfig = default!;
    [Dependency] private SatiationSystem _satiation = default!;

    private static readonly SatiationValue MealLimit = "MealLimit";

    private bool IsSolidMeal(EntityUid food)
    {
        return TryComp<EdibleComponent>(food, out var edible) && edible.Edible == Food && !HasComp<PillComponent>(food);
    }

    private bool IsTooFullForMeal(EntityUid eater, EntityUid food, bool showPopup)
    {
        if (!IsSolidMeal(food) || !TryComp<SatiationComponent>(eater, out var satiation) ||
            !_satiation.IsValueInRange((eater, satiation), SatiationSystem.Hunger, above: MealLimit))
            return false;

        if (showPopup)
            _popup.PopupEntity(Loc.GetString("cmu-meal-too-full"), eater, eater);
        return true;
    }

    private bool ShouldAutoIngest(EntityUid consumer)
    {
        if (_net.IsClient)
            return _cfg.GetCVar(CCVars.CMUAutoIngestEnabled);

        return !TryComp<ActorComponent>(consumer, out var actor) ||
            _netConfig.GetClientCVar(actor.PlayerSession.Channel, CCVars.CMUAutoIngestEnabled);
    }
}

using Content.Server.CMU14.Round.Antags.ColonyBounty;
using Content.Server.CMU14.Systems;
using Content.Server.Damage.Systems;
using Content.Server.Popups;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.CMU14.Round.Antags.Cannibal;
using Content.Shared.CMU14.Round.Antags.ColonyBounty;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Paper;
using Content.Shared.Tag;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Round.Antags.Cannibal;

/// <summary>
/// Tracks a cannibal's meals: every piece of human meat eaten escalates the CMB response
/// and raises the bounty on them.
/// </summary>
public sealed partial class CannibalMealSystem : EntitySystem
{
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private WantedSystem _wanted = default!;
    [Dependency] private ColonyBountySystem _colonyBounty = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private StaminaSystem _stamina = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    private const float BadFoodStaminaDamage = 15f;

    private static readonly ProtoId<TagPrototype> MeatTag = "Meat";
    private static readonly ProtoId<ReagentPrototype> RawProtein = "UncookedAnimalProteins";
    private static readonly ProtoId<ReagentPrototype> Protein = "Protein";
    private static readonly ProtoId<DamageGroupPrototype> BruteGroup = "Brute";
    private static readonly ProtoId<DamageGroupPrototype> BurnGroup = "Burn";

    public override void Initialize()
    {
        SubscribeLocalEvent<CannibalComponent, IngestingEvent>(OnIngesting);
        SubscribeLocalEvent<MetaDataComponent, FullyEatenEvent>(OnFoodEaten);
    }

    private void OnIngesting(Entity<CannibalComponent> eater, ref IngestingEvent args)
    {
        if (!HasComp<CMUHumanMeatComponent>(args.Food) && !CMUHumanMeat.IsHumanFlesh(MetaData(args.Food).EntityPrototype))
            return;

        var raw = args.Split.GetTotalPrototypeQuantity(RawProtein);
        if (raw <= 0)
            return;

        args.Split.RemoveReagent(RawProtein, raw);
        args.Split.AddReagent(Protein, raw);
    }

    private void OnFoodEaten(Entity<MetaDataComponent> food, ref FullyEatenEvent args)
    {
        var eater = args.Eater;
        if (!TryComp(eater, out CannibalComponent? cannibal))
            return;

        // Drinks and pills stay untouched or they die of thirst with their meds.
        if (!TryComp<EdibleComponent>(food, out var edible)
            || edible.Edible != IngestionSystem.Food)
            return;

        var prototype = food.Comp.EntityPrototype;
        var carvedMeat = CompOrNull<CMUHumanMeatComponent>(food);
        if (carvedMeat != null || CMUHumanMeat.IsHumanFlesh(prototype) || _tag.HasTag(food, MeatTag))
        {
            var heal = new DamageSpecifier(_proto.Index<DamageGroupPrototype>(BruteGroup), -2)
                + new DamageSpecifier(_proto.Index<DamageGroupPrototype>(BurnGroup), -1);
            _damageable.TryChangeDamage(eater, heal, true);

            // Only human stock escalates the CMB response.
            if (carvedMeat?.WholeSlab != true && !CMUHumanMeat.IsHumanStock(prototype))
                return;

            cannibal.MealsEaten++;
            _popup.PopupEntity(Loc.GetString("cmu-cannibal-meal",
                ("count", cannibal.MealsEaten)), eater, eater);

            if (cannibal.MealsEaten == 1)
            {
                var bounty = EnsureComp<ColonyBountyComponent>(eater);
                bounty.Bounty = 1200;
                bounty.Reason = "cmu-bounty-reason-cannibal";
                bounty.RecordName = "cmu-bounty-record-cannibal";
                bounty.CapturedFaxPaper = "CMUPaperColonyAntagCaptured";
            }
            else
            {
                var bounty = EnsureComp<ColonyBountyComponent>(eater);
                bounty.Bounty += 800;
                _colonyBounty.SyncRecordBounty(eater, bounty);
            }

            var heading = Loc.GetString("cmu-cannibal-fax-title");
            _wanted.SendFaxToGroup(
                ColonyCmbFax.MarshalBureauFaxGroup,
                heading,
                ColonyCmbFax.Build(heading,
                    Loc.GetString("cmu-cannibal-fax-body", ("count", cannibal.MealsEaten))),
                "paper_stamp-cmb",
                new List<StampDisplayInfo>
                {
                    new() { StampedColor = Color.FromHex("#b0901b"), StampedName = "CMB" },
                }, ColonyCmbFax.CmbPaperPrototype);
            return;
        }

        _stamina.TakeStaminaDamage(eater, BadFoodStaminaDamage);
        _popup.PopupEntity(Loc.GetString("cmu-cannibal-diet", ("food", food)), eater, eater);
    }
}

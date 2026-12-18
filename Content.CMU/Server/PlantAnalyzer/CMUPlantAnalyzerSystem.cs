using System.Linq;
using System.Text;
using Content.Shared._RMC14.Chat;
using Content.Shared._RMC14.Chemistry.Reagent;
using Content.Shared.Botany.Components;
using Content.Shared.Botany.Items.Components;
using Content.Shared.Botany.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.CMU14.PlantAnalyzer;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;

namespace Content.Server.CMU14.PlantAnalyzer;

public sealed partial class CMUPlantAnalyzerSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private BotanySystem _botany = default!;
    [Dependency] private SharedCMChatSystem _cmChat = default!;
    [Dependency] private PlantTraySystem _plantTray = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private RMCReagentSystem _reagent = default!;
    [Dependency] private SharedSolutionContainerSystem _solution = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUPlantAnalyzerComponent, AfterInteractEvent>(OnAfterInteract);
    }

    private void OnAfterInteract(Entity<CMUPlantAnalyzerComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;

        if (!TryReadPlant(target, out var plant, out var data, out var holder, out var tray, out var reagents))
        {
            // Anything else (tables, racks) is left alone, so the analyzer can still be put down on it.
            if (HasComp<PlantTrayComponent>(target) || HasComp<SeedComponent>(target) || HasComp<ProduceComponent>(target))
            {
                args.Handled = true;
                _popup.PopupEntity(Loc.GetString("cmu-plant-analyzer-nothing", ("analyzer", ent.Owner), ("target", target)),
                    args.User, args.User, PopupType.SmallCaution);
            }

            return;
        }

        args.Handled = true;
        _audio.PlayPvs(ent.Comp.ScanSound, ent);

        var sb = new StringBuilder();
        var plantName = data != null && !string.IsNullOrEmpty(data.Name) ? Loc.GetString(data.Name) : Name(target);
        sb.Append(Loc.GetString("cmu-plant-analyzer-header", ("target", target), ("plant", plantName)));
        sb.Append('\n').Append(Loc.GetString("cmu-plant-analyzer-general",
            ("endurance", MathF.Round(plant.Endurance, 1)),
            ("yield", plant.Yield),
            ("lifespan", MathF.Round(plant.Lifespan, 1)),
            ("maturation", MathF.Round(plant.Maturation, 1)),
            ("production", MathF.Round(plant.Production, 1)),
            ("potency", MathF.Round(plant.Potency, 1))));

        if (holder != null)
        {
            sb.Append('\n').Append(holder.Dead
                ? Loc.GetString("cmu-plant-analyzer-dead")
                : Loc.GetString("cmu-plant-analyzer-holder",
                    ("health", MathF.Round(holder.Health, 1)),
                    ("endurance", MathF.Round(plant.Endurance, 1)),
                    ("age", holder.Age),
                    ("ready", holder.ReadyForHarvest ? "yes" : "no")));
        }

        if (tray != null)
        {
            sb.Append('\n').Append(Loc.GetString("cmu-plant-analyzer-tray",
                ("water", MathF.Round(tray.WaterLevel)),
                ("maxWater", MathF.Round(tray.MaxWaterLevel)),
                ("nutrients", MathF.Round(tray.NutritionLevel)),
                ("maxNutrients", MathF.Round(tray.MaxNutritionLevel)),
                ("weeds", MathF.Round(tray.WeedLevel, 1)),
                ("pests", MathF.Round(tray.PestLevel, 1)),
                ("toxins", MathF.Round(tray.ToxinLevel))));
        }

        if (reagents is { Count: > 0 })
        {
            sb.Append('\n').Append(Loc.GetString("cmu-plant-analyzer-reagents-header"));
            foreach (var (reagent, quantity) in reagents)
            {
                sb.Append('\n').Append(Loc.GetString("cmu-plant-analyzer-reagent", ("reagent", reagent), ("quantity", quantity)));
            }
        }

        _cmChat.ChatMessageToOne(sb.ToString(), args.User);
    }

    /// <summary>Finds the plant genetics behind a tray, a planted plant, a seed packet or a piece of produce.</summary>
    private bool TryReadPlant(
        EntityUid target,
        out PlantComponent plant,
        out PlantDataComponent? data,
        out PlantHolderComponent? holder,
        out PlantTrayComponent? tray,
        out List<(string Reagent, string Quantity)>? reagents)
    {
        plant = default!;
        data = null;
        holder = null;
        tray = null;
        reagents = null;

        if (TryComp(target, out tray))
        {
            if (!_plantTray.TryGetPlant((target, tray), out var planted))
                return false;

            target = planted.Value;
        }

        if (TryComp(target, out PlantComponent? livePlant))
        {
            plant = livePlant;
            TryComp(target, out data);
            TryComp(target, out holder);
            return true;
        }

        if (TryComp(target, out SeedComponent? seed))
        {
            if (!_botany.TryGetPlantComponent(seed.PlantData, seed.PlantProtoId, out PlantComponent? seedPlant))
                return false;

            plant = seedPlant;
            _botany.TryGetPlantComponent(seed.PlantData, seed.PlantProtoId, out data);
            return true;
        }

        if (TryComp(target, out ProduceComponent? produce))
        {
            if (!_botany.TryGetPlantComponent(produce.PlantData, produce.PlantProtoId, out PlantComponent? producePlant))
                return false;

            plant = producePlant;
            _botany.TryGetPlantComponent(produce.PlantData, produce.PlantProtoId, out data);

            if (_solution.TryGetSolution(target, produce.TargetSolution, out _, out var solution))
            {
                reagents = solution.Contents
                    .Select(r => (
                        _reagent.TryIndex(r.Reagent.Prototype, out var reagent) ? reagent.LocalizedName : r.Reagent.Prototype.Id,
                        r.Quantity.ToString()))
                    .ToList();
            }

            return true;
        }

        return false;
    }
}

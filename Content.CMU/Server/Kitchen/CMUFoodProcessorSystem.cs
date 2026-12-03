using System.Linq;
using Content.Server._RMC14.Power;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.Kitchen;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Tools.Systems;
using Content.Shared.Whitelist;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Kitchen;

/// <summary>
/// CM13 food processor: one ingredient at a time goes in, switching the powered machine on turns it into the recipe's
/// output on the processor's tile after the recipe's time.
/// </summary>
public sealed partial class CMUFoodProcessorSystem : EntitySystem
{
    private const string AnchoringQuality = "Anchoring";

    [Dependency] private AppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private RMCPowerSystem _power = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private SkillsSystem _skills = default!;
    [Dependency] private SharedStackSystem _stack = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUFoodProcessorComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<CMUFoodProcessorComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<CMUFoodProcessorComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<CMUFoodProcessorComponent, ExaminedEvent>(OnExamined);
    }

    private void OnInit(Entity<CMUFoodProcessorComponent> ent, ref ComponentInit args)
    {
        _container.EnsureContainer<Container>(ent, ent.Comp.ContainerId);
    }

    private void OnExamined(Entity<CMUFoodProcessorComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !_container.TryGetContainer(ent, ent.Comp.ContainerId, out var container))
            return;

        foreach (var item in container.ContainedEntities)
        {
            args.PushMarkup(Loc.GetString("cmu-food-processor-examine-contents", ("item", item)));
        }
    }

    private void OnInteractUsing(Entity<CMUFoodProcessorComponent> ent, ref InteractUsingEvent args)
    {
        // Wrenches fall through to Anchorable, like CM13's wrenchable processor.
        if (args.Handled || _tool.HasQuality(args.Used, AnchoringQuality))
            return;

        args.Handled = true;
        var user = args.User;
        if (ent.Comp.ProcessingEnd != null)
        {
            _popup.PopupEntity(Loc.GetString("cmu-food-processor-busy"), ent, user, PopupType.SmallCaution);
            return;
        }

        var container = _container.EnsureContainer<Container>(ent, ent.Comp.ContainerId);
        if (container.ContainedEntities.Count > 0)
        {
            _popup.PopupEntity(Loc.GetString("cmu-food-processor-full"), ent, user, PopupType.SmallCaution);
            return;
        }

        if (FindRecipe(ent.Comp, args.Used) is not { } recipe)
        {
            _popup.PopupEntity(Loc.GetString("cmu-food-processor-no-recipe"), ent, user, PopupType.SmallCaution);
            return;
        }

        if (recipe.Skills.Count > 0 && !_skills.HasAllSkills(user, recipe.Skills))
        {
            _popup.PopupEntity(Loc.GetString(recipe.SkillPopup ?? "cmu-food-processor-unskilled"), ent, user, PopupType.SmallCaution);
            return;
        }

        // One piece of a stack at a time: each piece is one product.
        var used = args.Used;
        if (TryComp(used, out StackComponent? stack) && stack.Count > 1 &&
            _stack.Split(used, 1, Transform(ent).Coordinates) is { } single)
        {
            used = single;
        }

        if (!_container.Insert(used, container))
            return;

        _popup.PopupEntity(Loc.GetString("cmu-food-processor-insert-user", ("item", used), ("machine", ent)),
            ent, user);
    }

    private void OnActivate(Entity<CMUFoodProcessorComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex || HasComp<XenoComponent>(args.User))
            return;

        args.Handled = true;
        if (!_power.IsPowered(ent))
            return;

        if (ent.Comp.ProcessingEnd != null)
        {
            _popup.PopupEntity(Loc.GetString("cmu-food-processor-busy"), ent, args.User, PopupType.SmallCaution);
            return;
        }

        if (!_container.TryGetContainer(ent, ent.Comp.ContainerId, out var container) ||
            container.ContainedEntities.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("cmu-food-processor-empty"), ent, args.User, PopupType.SmallCaution);
            return;
        }

        var time = TimeSpan.Zero;
        foreach (var item in container.ContainedEntities)
        {
            if (FindRecipe(ent.Comp, item) is { } recipe)
                time += recipe.Time;
        }

        ent.Comp.ProcessingEnd = _timing.CurTime + time;
        Dirty(ent);
        _appearance.SetData(ent, CMUFoodProcessorVisuals.Processing, true);
        _audio.PlayPvs(ent.Comp.Sound, ent);
        _popup.PopupEntity(Loc.GetString("cmu-food-processor-start-others", ("user", args.User), ("machine", ent)),
            ent, Filter.PvsExcept(args.User), true);
        _popup.PopupEntity(Loc.GetString("cmu-food-processor-start-user", ("machine", ent)), ent, args.User);
    }

    /// <summary>First recipe whose inputs (or their children) or whitelist match the ingredient, like CM13's istype.</summary>
    private CMUFoodProcessorRecipe? FindRecipe(CMUFoodProcessorComponent comp, EntityUid item)
    {
        var proto = Prototype(item);
        foreach (var recipe in comp.Recipes)
        {
            if (recipe.Whitelist != null && _whitelist.IsValid(recipe.Whitelist, item))
                return recipe;

            if (proto == null || recipe.Inputs.Count == 0)
                continue;

            foreach (var parent in _prototypes.EnumerateParents<EntityPrototype>(proto, true))
            {
                if (recipe.Inputs.Contains(parent.ID))
                    return recipe;
            }
        }

        return null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUFoodProcessorComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.ProcessingEnd is not { } end || end > now)
                continue;

            comp.ProcessingEnd = null;
            Dirty(uid, comp);
            _appearance.SetData(uid, CMUFoodProcessorVisuals.Processing, false);

            if (_container.TryGetContainer(uid, comp.ContainerId, out var container))
            {
                var coords = Transform(uid).Coordinates;
                foreach (var item in container.ContainedEntities.ToArray())
                {
                    var recipe = FindRecipe(comp, item);
                    if (recipe != null)
                        SpawnAtPosition(recipe.Output, coords);

                    QueueDel(item);
                }
            }

            _popup.PopupEntity(Loc.GetString("cmu-food-processor-finished", ("machine", uid)), uid);
        }
    }
}

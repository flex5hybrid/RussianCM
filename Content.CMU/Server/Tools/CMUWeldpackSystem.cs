using Content.Server.Administration.Logs;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.CMU14.Tools;
using Content.Shared.Damage.Systems;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Popups;
using Content.Shared.Tools.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Tools;

/// <summary>
///     CM13 weldpack behaviour on top of the welderpack fuel components: a welder used on the kit is refilled from
///     it, and a lit one may set it off.
/// </summary>
public sealed partial class CMUWeldpackSystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedSolutionContainerSystem _solution = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUWeldpackComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<CMUWeldpackComponent, ExaminedEvent>(OnExamined);
    }

    private void OnInteractUsing(Entity<CMUWeldpackComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp(args.Used, out WelderComponent? welder))
            return;

        args.Handled = true;
        var lit = _toggle.IsActivated(args.Used);
        if (lit && _random.Prob(ent.Comp.LitExplodeChance))
        {
            _adminLog.Add(LogType.Explosion, LogImpact.High,
                $"{ToPrettyString(args.User):player} set off {ToPrettyString(ent):weldpack} with lit {ToPrettyString(args.Used):welder}");
            _popup.PopupEntity(Loc.GetString("cmu-weldpack-stupid"), args.User, args.User, PopupType.LargeCaution);
            _damageable.TryChangeDamage(ent.Owner, ent.Comp.LitExplodeDamage, true, origin: args.User);
            return;
        }

        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.Solution, out var packSoln, out var pack) ||
            !_solution.TryGetSolution(args.Used, welder.FuelSolutionName, out var welderSoln, out var welderSolution))
        {
            return;
        }

        if (welderSolution.AvailableVolume <= FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("cmu-weldpack-welder-full", ("pack", ent.Owner)), args.User, args.User);
            return;
        }

        if (pack.Volume <= FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("cmu-weldpack-empty", ("pack", ent.Owner)), args.User, args.User);
            return;
        }

        if (lit)
            _popup.PopupEntity(Loc.GetString("cmu-weldpack-close"), args.User, args.User, PopupType.MediumCaution);

        var fuel = _solution.SplitSolution(packSoln.Value, FixedPoint2.Min(welderSolution.AvailableVolume, pack.Volume));
        _solution.TryAddSolution(welderSoln.Value, fuel);
        _audio.PlayPvs(welder.WelderRefill, ent);
        _popup.PopupEntity(Loc.GetString("cmu-weldpack-refilled"), args.User, args.User);
    }

    private void OnExamined(Entity<CMUWeldpackComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var damaged = _damageable.GetTotalDamage(ent.Owner) > FixedPoint2.Zero;
        args.PushMarkup(Loc.GetString(damaged ? ent.Comp.DamagedExamine : ent.Comp.IntactExamine, ("pack", ent.Owner)));
    }
}

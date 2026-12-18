using Content.Shared.CMU14.Round.Antags.CLFSleeperAgent;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Shared.Prototypes;
using CLFMemberComponent = Content.Shared.CMU14.Threats.Mobs.CLF.CLFMemberComponent;

namespace Content.Client.CMU14.Threats.Mobs.CLF;

public sealed partial class CLFTeamIconSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototype = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CLFMemberComponent, GetStatusIconsEvent>(OnGetCLFIcon);
        SubscribeLocalEvent<CLFSleeperAgentComponent, GetStatusIconsEvent>(OnGetSleeperIcon);
    }

    private void OnGetSleeperIcon(Entity<CLFSleeperAgentComponent> ent, ref GetStatusIconsEvent args)
    {
        if (!HasComp<CLFMemberComponent>(ent) && _prototype.TryIndex<FactionIconPrototype>("CMUCLFSleeperIcon", out var icon))
            args.StatusIcons.Add(icon);
    }

    private static readonly ProtoId<FactionIconPrototype> CellIcon = "CLFFaction";

    private void OnGetCLFIcon(Entity<CLFMemberComponent> ent, ref GetStatusIconsEvent args)
    {
        if (!_prototype.TryIndex(ent.Comp.StatusIcon, out var iconPrototype) ||
            !_prototype.TryIndex(CellIcon, out var cellIcon) || cellIcon.ShowTo == null)
            return;

        // The ballot selects the artwork. Membership controls who sees it for every INSFOR faction.
        args.StatusIcons.Add(new StatusIconData
        {
            Icon = iconPrototype.Icon,
            Priority = iconPrototype.Priority,
            LocationPreference = iconPrototype.LocationPreference,
            Layer = iconPrototype.Layer,
            Offset = iconPrototype.Offset,
            VisibleToGhosts = cellIcon.VisibleToGhosts,
            VisibleToAdminGhosts = cellIcon.VisibleToAdminGhosts,
            HideInContainer = iconPrototype.HideInContainer,
            HideOnStealth = iconPrototype.HideOnStealth,
            ShowTo = cellIcon.ShowTo,
            IsShaded = cellIcon.IsShaded,
        });
    }
}

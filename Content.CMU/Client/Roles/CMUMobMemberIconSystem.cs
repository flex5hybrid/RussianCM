using Content.Shared.CMU14.Roles;
using Content.Shared.StatusIcon.Components;

namespace Content.Client.CMU14.Roles;

public sealed partial class CMUMobMemberIconSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUMobMemberComponent, GetStatusIconsEvent>(OnGetStatusIcons);
    }

    private void OnGetStatusIcons(Entity<CMUMobMemberComponent> ent, ref GetStatusIconsEvent args)
    {
        if (ProtoMan.Resolve(ent.Comp.StatusIcon, out var icon))
            args.StatusIcons.Add(icon);
    }
}

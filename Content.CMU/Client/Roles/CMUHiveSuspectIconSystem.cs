using Content.Shared.CMU14.Roles;
using Content.Shared.NPC.Components;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Client.Player;

namespace Content.Client.CMU14.Roles;

public sealed partial class CMUHiveSuspectIconSystem : EntitySystem
{
    [Dependency] private IPlayerManager _players = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUHiveSuspectComponent, GetStatusIconsEvent>(OnIcons);
    }

    private void OnIcons(Entity<CMUHiveSuspectComponent> ent, ref GetStatusIconsEvent args)
    {
        if (TryComp(_players.LocalEntity, out NpcFactionMemberComponent? member) &&
            member.Factions.Contains("GOVFOR") &&
            ProtoMan.TryIndex<FactionIconPrototype>("CMUHiveSuspectIcon", out var icon))
            args.StatusIcons.Add(icon);
    }
}

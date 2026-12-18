using Content.Server.Ghost.Roles.Components;
using Content.Shared.CMU14.Threats;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.Ops.ThirdParty;

[RegisterComponent]
public sealed partial class CMUDeploymentOrdersComponent : Component
{
    public readonly List<string> Lines = new();
}

public sealed partial class ThirdPartySystem
{
    private void AssignDeploymentOrders(ThirdPartyPrototype party, IEnumerable<EntityUid> members)
    {
        if (!Loc.TryGetString("cmu-primer-party-" + party.ID.ToLowerInvariant(), out var relations))
            return;

        foreach (var member in members)
        {
            var lines = EnsureComp<CMUDeploymentOrdersComponent>(member).Lines;
            lines.Clear();
            lines.Add(party.DisplayName ?? Name(member));
            lines.Add(relations);
            lines.Add(Loc.GetString("cmu-primer-escalation"));
            if (TryComp<GhostRoleComponent>(member, out var role))
                lines.Add(FormattedMessage.RemoveMarkupPermissive(role.RoleRules));
        }
    }
}

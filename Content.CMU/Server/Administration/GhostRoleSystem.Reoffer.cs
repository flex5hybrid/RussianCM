using System.Diagnostics.CodeAnalysis;
using Robust.Shared.Player;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.Mind.Components;

namespace Content.Server.Ghost.Roles;

public sealed partial class GhostRoleSystem
{
    public bool CMUTryReoffer(EntityUid uid, [NotNullWhen(true)] out GhostRoleComponent? role)
    {
        role = null;
        if (TerminatingOrDeleted(uid) || HasComp<ActorComponent>(uid) ||
            TryComp<MindContainerComponent>(uid, out var mind) && mind.HasMind ||
            HasComp<GhostRoleRaffleComponent>(uid) || IsPendingForceRole(uid) || IsBlockedXenoGhostRole(uid))
            return false;

        role = EnsureComp<GhostRoleComponent>(uid);
        UnregisterGhostRole((uid, role));
        role.Taken = false;
        role.RaffleConfig = null;
        EnsureComp<GhostTakeoverAvailableComponent>(uid);
        RegisterGhostRole((uid, role));
        return true;
    }
}

using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared.Actions.Components;
using Robust.Shared.Player;

namespace Content.Shared.Actions;

public abstract partial class SharedActionsSystem
{
    private void OnWarriorLungeRequest(CMUWarriorLungeRequest msg, EntitySessionEventArgs args)
    {
        if (msg.Request == null || !TryComp<WorldTargetActionComponent>(GetEntity(msg.Request.Action), out var action) ||
            action.Event is not XenoLungeActionEvent lunge)
            return;

        // Action events belong to the action entity. Restrict this input tick to its request.
        lunge.LaunchTick = msg.LaunchTick;
        lunge.AimAtInput = GetCoordinates(msg.Aim);
        try
        {
            OnActionRequest(msg.Request, args);
        }
        finally
        {
            lunge.LaunchTick = null;
            lunge.AimAtInput = null;
        }
    }
}

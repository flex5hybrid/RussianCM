using Content.Shared.Actions;
using Robust.Shared.Map; // CMU14

namespace Content.Shared._RMC14.Xenonids.Charge.CursorCharge;

// CMU14 class: carry the initial cursor position across the validated action.
public sealed partial class XenoCursorChargingActionEvent : InstantActionEvent
{
    public MapCoordinates? Aim;
}

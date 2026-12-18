using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.Xenonids.Heatshield;

public sealed partial class XenoAbsorbActionEvent : InstantActionEvent;

public sealed partial class XenoFuelJumpActionEvent : WorldTargetActionEvent;

[Serializable, NetSerializable]
public sealed partial class XenoFuelJumpDoAfterEvent : SimpleDoAfterEvent
{
    [DataField]
    public NetCoordinates Coordinates;

    public XenoFuelJumpDoAfterEvent(NetCoordinates coordinates)
    {
        Coordinates = coordinates;
    }
}

public sealed partial class XenoFireSweepActionEvent : WorldTargetActionEvent;

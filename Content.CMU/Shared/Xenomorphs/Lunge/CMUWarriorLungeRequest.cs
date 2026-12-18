using Content.Shared.Actions;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._RMC14.Xenonids.Lunge;

// LastRealTick dates the marine on screen. LaunchTick dates the local Warrior's input.
[Serializable, NetSerializable]
public sealed class CMUWarriorLungeRequest(RequestPerformActionEvent request, GameTick launchTick, NetCoordinates aim) : EntityEventArgs
{
    public readonly RequestPerformActionEvent Request = request;
    public readonly GameTick LaunchTick = launchTick;
    public readonly NetCoordinates Aim = aim;
}

public sealed partial class XenoLungeActionEvent
{
    public GameTick? LaunchTick;
    public EntityCoordinates? AimAtInput;
}

[ByRefEvent]
public record struct CMUGetLungeOriginEvent(GameTick LaunchTick, MapCoordinates Origin);

// Local to the server. Only a pose from the selected target's movement history can grant grace.
[ByRefEvent]
public record struct CMUGetLungeGraceEvent(MapCoordinates Aim, Robust.Shared.Physics.Transform? Pose = null);

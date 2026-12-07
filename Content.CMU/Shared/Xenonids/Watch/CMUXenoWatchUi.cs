using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.Xenonids.Watch;

/// <summary>
/// One xeno entry shown by the CMU watch window. Mirrors the richer DwarfMarineCorps entry,
/// including the health, plasma and evolution values used by its progress bars.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct CMUXeno(
    NetEntity Entity,
    string Name,
    EntProtoId? Id,
    FixedPoint2 Health,
    FixedPoint2 Plasma,
    FixedPoint2 Evo,
    bool Leader = false,
    EntProtoId? StrainOf = null,
    bool Queen = false,
    bool King = false);

/// <summary>
/// State for the CMU watch window. Sent in addition to the base <see cref="XenoWatchBuiState"/>
/// so the richer window can be rendered without changing the upstream state contract.
/// </summary>
[Serializable, NetSerializable]
public sealed class CMUXenoWatchBuiState(
    List<CMUXeno> xenos,
    int burrowedLarva,
    int xenoCount,
    FixedPoint2 tierTwoSlots,
    FixedPoint2 tierThreeSlots,
    bool isQueen = false,
    bool canSetLeader = false) : BoundUserInterfaceState
{
    public readonly List<CMUXeno> Xenos = xenos;
    public readonly int BurrowedLarva = burrowedLarva;
    public readonly int XenoCount = xenoCount;
    public readonly FixedPoint2 TierTwoSlots = tierTwoSlots;
    public readonly FixedPoint2 TierThreeSlots = tierThreeSlots;
    public readonly bool IsQueen = isQueen;
    public readonly bool CanSetLeader = canSetLeader;
}

[Serializable, NetSerializable]
public sealed class CMUXenoWatchBuiHealingMsg(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class CMUXenoWatchBuiTransferPlasmaMsg(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class CMUXenoWatchBuiLeaderMsg(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class CMUXenoWatchBuiStopMsg : BoundUserInterfaceMessage;

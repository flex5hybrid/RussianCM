using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Administration;

[Serializable, NetSerializable]
public sealed class CMULocalLoocMuteEvent(HashSet<NetUserId> players) : EntityEventArgs
{
    public readonly HashSet<NetUserId> Players = players;
}

using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Insurgency;

[Serializable, NetSerializable]
public sealed partial class CMURebuildDoorDoAfterEvent : SimpleDoAfterEvent;

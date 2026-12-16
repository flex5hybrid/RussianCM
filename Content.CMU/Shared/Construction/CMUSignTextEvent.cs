using Content.Shared._RMC14.Dialog;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Construction;

[Serializable, NetSerializable]
public sealed record CMUSignTextEvent(NetEntity User, string Message = "") : DialogInputEvent(Message);

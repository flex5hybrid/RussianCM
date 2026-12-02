using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Cmtv;

// Each message is sent only to the camera or the selected player's session.
[Serializable, NetSerializable]
public sealed class CmtvDisplayEvent(NetEntity owner, CmtvDisplay mode, string caption = "") : EntityEventArgs
{
    public readonly NetEntity Owner = owner;
    public readonly CmtvDisplay Mode = mode;
    public readonly string Caption = caption;
}

[Serializable, NetSerializable]
public enum CmtvDisplay : byte
{
    Off,
    Standby,
    Broadcast,
    Offered,
    OnAir,
}

[Serializable, NetSerializable]
public sealed class CmtvHandoffEvent : EntityEventArgs;

[Serializable, NetSerializable]
public sealed class CmtvClearCaptionsEvent : EntityEventArgs;

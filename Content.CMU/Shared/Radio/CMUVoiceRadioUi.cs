using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Radio;

[Serializable, NetSerializable]
public enum CMUVoiceRadioUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class CMUVoiceRadioBuiMessage(string? channel) : BoundUserInterfaceMessage
{
    /// <summary>A null channel toggles the power of the radio owning the interface.</summary>
    public string? Channel { get; } = channel;
}

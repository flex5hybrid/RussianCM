using Robust.Shared.Serialization;

namespace Content.Shared._RuCM.VoiceChat;

[Serializable, NetSerializable]
public sealed class BrowserVoicePair(bool disconnect) : EntityEventArgs
{
    public bool Disconnect { get; } = disconnect;
}

[Serializable, NetSerializable]
public sealed class BrowserVoiceState(string ticket, bool connected, bool microphone) : EntityEventArgs
{
    public ushort Tools;
    public string Ticket { get; } = ticket;
    public bool Connected { get; } = connected;
    public bool Microphone { get; } = microphone;
}

// The game controls the route. The browser may only submit audio for the current stream.
[Serializable, NetSerializable]
public sealed class BrowserVoiceControl : EntityEventArgs
{
    public byte Route;
    public byte Speech;
    public ushort Stream;
    public string Channel = "";
    public float[] Settings = [];
    public Guid[] Adjusted = [];
    public float[] Gains = [];
    public Guid[] Muted = [];
}

[Serializable, NetSerializable]
public sealed class BrowserVoiceTool(byte action) : EntityEventArgs
{
    // 0..31 select a microphone by index, 32 and 33 toggle local recording and replay.
    public byte Action { get; } = action;
}

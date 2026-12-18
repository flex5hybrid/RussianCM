using Content.Shared.Audio.Jukebox;
using Content.Shared.Radio;
using Robust.Shared.Prototypes;

namespace Content.Shared._RuMC14.Broadcast;

[RegisterComponent]
public sealed partial class BroadcastRadioComponent : Component
{
    [DataField] public BroadcastRadioMode Mode;
    [DataField] public bool Portable;
    [DataField] public float Range = 2f;
    [DataField] public bool Enabled;
    [DataField] public ProtoId<RadioChannelPrototype> Channel = "RuCMBroadcastNews";
    [DataField] public List<ProtoId<JukeboxPrototype>> Catalog = new();
    public ProtoId<JukeboxPrototype>? Track;
    public TimeSpan StartedAt;
    public TimeSpan? EndsAt;
    public TimeSpan NextAnnouncement;
    public int VolumeIndex = 1;
}

public enum BroadcastRadioMode : byte
{
    Receiver,
    Transmitter,
    Repeater,
}

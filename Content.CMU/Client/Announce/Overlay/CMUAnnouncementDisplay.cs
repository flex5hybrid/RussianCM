using System.Numerics;
using Content.Shared._RMC14.Announce;
using Robust.Shared.Prototypes;
using Content.Shared.CMU14.Announce.Overlay;
using Content.Shared.CMU14.Announce.Overlay.Animations;
using Content.Client._RMC14.Announce;

namespace Content.Client.CMU14.Announce.Overlay;

public sealed class CMUAnnouncementDisplay
{
    public required EntProtoId PresetId;
    public required CMUAnnouncementPresetComponent Preset;
    public required string Text;
    public string? Title;
    public Color Accent;
    public string? SpeakerName;
    public string? SpeakerJob;
    public NetEntity? Speaker;
    public EntityUid? Portrait;
    public CMUAnnouncementOverride Settings;
    public float Scale = 1;
    public float ScreenScale = 1;
    public Vector2 Pivot;
    public bool AvoidHud;
    public long Order;
}

using Robust.Shared.Prototypes;
using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay.Animations;

namespace Content.Shared.CMU14.Announce.Overlay;

public readonly record struct CMUAnnouncementOverlay(
    EntProtoId<CMUAnnouncementPresetComponent> Preset,
    string Text,
    EntityUid? Speaker = null,
    string? SpeakerName = null,
    string? Title = null,
    Color? Accent = null);

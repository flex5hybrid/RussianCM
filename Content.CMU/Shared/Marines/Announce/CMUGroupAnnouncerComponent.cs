using Content.Shared._RMC14.Announce;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Content.Shared.CMU14.Announce.Overlay;

namespace Content.Shared._RMC14.Marines.Announce;

/// <summary>
/// A communications console or tablet that announces only to mobs in <see cref="Group"/> (and ghosts), under its own
/// header and colour instead of the faction-wide command broadcast.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUGroupAnnouncerComponent : Component
{
    [DataField(required: true)]
    public string Group = string.Empty;

    /// <summary>
    /// The radio net (channel faction) the group hears announcements on: members must be alive, awake and wearing a
    /// headset carrying one of its channels. Null lets every member hear it.
    /// </summary>
    [DataField]
    public string? Net;

    [DataField]
    public LocId Header = "cmu-announcement-group-header-default";

    [DataField]
    public Color Color = Color.FromHex("#3FA9F5");

    [DataField]
    public Color TextColor = Color.FromHex("#CDE8FA");

    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/_RMC14/Announcements/ARES/attention_jingle.ogg");

    /// <summary>
    /// The on-screen announcement overlay preset shown to the group, if any.
    /// </summary>
    [DataField]
    public EntProtoId<CMUAnnouncementPresetComponent>? Preset;
}

/// <summary>Announcement groups this mob listens to, see <see cref="CMUGroupAnnouncerComponent"/>.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUAnnouncementGroupMemberComponent : Component
{
    [DataField]
    public HashSet<string> Groups = new();
}

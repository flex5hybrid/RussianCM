using Content.Shared._RMC14.Announce;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.Announce.Overlay;

namespace Content.Shared.CMU14.Rules.FirstDeployment;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMUFirstDeploymentComponent : Component
{
    [DataField]
    public EntProtoId<CMUAnnouncementPresetComponent> Overlay = "CMUAnnouncementFirstDeployment";

    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(5);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? AnnounceAt;

    [DataField]
    public bool Announced;

    [DataField]
    public string? WarshipName;

    /// <summary>
    /// CMU14: the warship the first dropship left. Only its crew get the card, so another faction's ship is not named.
    /// </summary>
    [DataField]
    public EntityUid? Warship;

    [DataField]
    public LocId DefaultAssignment = "cmu-announcement-first-deployment-assignment-crew";
}

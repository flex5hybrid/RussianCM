using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Fax;

/// <summary>
///     A fax machine that receives <see cref="Paper"/> once, <see cref="Delay"/> after it spawns (the LBV Vigilance's
///     fax printing the HIG's orders from the Lasalle board shortly after the ship loads).
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMUBriefingFaxComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Paper;

    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(30);

    /// <summary>The sending fax's name, shown in the "received from" popup.</summary>
    [DataField]
    public LocId Sender = "cmu-briefing-fax-sender-default";

    [DataField, AutoPausedField]
    public TimeSpan? SendAt;
}

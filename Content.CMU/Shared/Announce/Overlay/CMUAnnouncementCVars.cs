using Robust.Shared;
using Robust.Shared.Configuration;
using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay.Animations;

namespace Content.Shared.CMU14.Announce.Overlay;

/// <summary>
/// CMU14: settings for the on-screen announcement overlay.
/// </summary>
[CVarDefs]
public sealed partial class CMUAnnouncementCVars : CVars
{
    public static readonly CVarDef<int> CMUAnnouncementMaxVisible =
        CVarDef.Create("cmu.announcement_max_visible", 2, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<string> CMUAnnouncementOverrides =
        CVarDef.Create("cmu.announcement_overrides", string.Empty, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> CMUAnnouncementPortraitGrace =
        CVarDef.Create("cmu.announcement_portrait_grace", 60f, CVar.SERVER);
}

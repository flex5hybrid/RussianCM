using Robust.Shared.Player;
using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay.Animations;

namespace Content.Shared.CMU14.Announce.Overlay;

[RegisterComponent]
[Access(typeof(CMUAnnouncementOverlaySystem))]
public sealed partial class CMUAnnouncementPortraitViewersComponent : Component
{
    public readonly Dictionary<ICommonSession, TimeSpan> Viewers = new();
}

using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay.Animations;
namespace Content.Shared.CMU14.Announce.Overlay;

public enum CMUAnnouncementTemplate : byte
{
    Banner,
    Portrait,
    TitleCard,
}

public enum CMUAnnouncementPosition : byte
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    MiddleCenter,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

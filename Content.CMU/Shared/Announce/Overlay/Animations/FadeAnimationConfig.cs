using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay;
namespace Content.Shared.CMU14.Announce.Overlay.Animations;

public sealed partial class FadeAnimationConfig : IAnnouncementAnimationConfig
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(2);
}

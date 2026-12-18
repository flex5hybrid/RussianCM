using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay;
namespace Content.Shared.CMU14.Announce.Overlay.Animations;

public sealed partial class TypewriterAnimationConfig : IAnnouncementAnimationConfig
{
    [DataField]
    public TimeSpan PrintSpeed = TimeSpan.FromSeconds(0.03);
}

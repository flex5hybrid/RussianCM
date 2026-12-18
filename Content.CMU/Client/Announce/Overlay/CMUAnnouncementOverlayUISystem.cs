using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay;
using Content.Shared.CMU14.Announce.Overlay.Animations;
using Content.Client._RMC14.Announce;

namespace Content.Client.CMU14.Announce.Overlay;

public sealed class CMUAnnouncementOverlayUISystem : EntitySystem
{
    public event Action<CMUAnnouncementOverlayMsg>? AnnouncementReceived;

    public override void Initialize()
    {
        SubscribeNetworkEvent<CMUAnnouncementOverlayMsg>(OnAnnouncementOverlay);
    }

    private void OnAnnouncementOverlay(CMUAnnouncementOverlayMsg msg, EntitySessionEventArgs args)
    {
        AnnouncementReceived?.Invoke(msg);
    }
}

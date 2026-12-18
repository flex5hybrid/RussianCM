using Content.Client.CMU14.Announce.Overlay;
using Content.Shared._RMC14.Announce;

// ReSharper disable once CheckNamespace
namespace Content.Client._RMC14.Announce;

// CMU14: observers see the classic GOVFOR/OPFOR portrait card and the HIG overwatch card one after the other.
public sealed partial class GeneralAnnounceUIController
{
    /// <summary>A classic card is showing or waiting.</summary>
    public bool CMUIsBusy =>
        _queuedAnnouncements.Count > 0 ||
        UIManager.ActiveScreen?.GetWidget<AnnouncementWidget>()?.ActiveAnnouncement != null;

    /// <summary>The overlay card the classic cards were waiting on is gone.</summary>
    public void CMUOverlayFinished()
    {
        if (UIManager.ActiveScreen?.GetWidget<AnnouncementWidget>()?.ActiveAnnouncement == null)
            TryShowNextQueuedAnnouncement();
    }

    /// <summary>Holds a classic card while an observer watches a card it must not overlap.</summary>
    private bool CMUWaitForOverlay(AnnouncementNetData announcement)
    {
        if (!UIManager.GetUIController<CMUAnnouncementUIController>().ObserverCardActive)
            return false;

        EnqueueAnnouncement(announcement);
        return true;
    }
}

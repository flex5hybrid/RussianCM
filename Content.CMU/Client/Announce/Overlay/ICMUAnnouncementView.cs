using Content.Shared._RMC14.Announce;
using Content.Shared.CMU14.Announce.Overlay;
using Content.Shared.CMU14.Announce.Overlay.Animations;
using Content.Client._RMC14.Announce;
namespace Content.Client.CMU14.Announce.Overlay;

public interface ICMUAnnouncementView
{
    void Setup(CMUAnnouncementDisplay display);

    void SetTitleProgress(float progress);

    void SetBody(string shown, int fade, bool cursor, bool cursorVisible);

    void SetPower(float power);

    void SetExit(float progress);

    void SetPulse(float pulse);
}

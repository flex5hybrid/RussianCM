using Content.Server.Administration.Logs;
using Content.Shared._RMC14.Announce;
using Content.Shared._RMC14.Xenonids.Evolution;
using Content.Server.Chat.Managers;
using Content.Shared._RMC14.Xenonids.Announce;
using Content.Shared._RMC14.Xenonids.Word;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Ghost.Components;
using Content.Shared.Popups;
using Robust.Server.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Content.Shared.CMU14.Announce.Overlay; // CMU14

namespace Content.Server._RMC14.Announce;

public sealed partial class XenoAnnounceSystem : SharedXenoAnnounceSystem
{
    // RMC14: queen announcements without an explicit overlay still get the Queen card.
    private static readonly EntProtoId<CMUAnnouncementPresetComponent> QueenAnnouncementOverlay = "CMUAnnouncementXenoQueen";

    /// <summary>Row tint for xeno announcements. A ground, not a highlight - the title and body sit on it.</summary>
    private static readonly Color AnnouncementBackground = Color.FromHex("#2A1740");

    /// <summary>Left rule down the row, matching the Queen Mother heading in the locale.</summary>
    private static readonly Color AnnouncementAccent = Color.FromHex("#7575F3");

    [Dependency] private IAdminLogManager _adminLogs = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private CMUAnnouncementOverlaySystem _announcementOverlay = default!; // RMC14
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Announce(EntityUid source, Filter filter, string message, string wrapped, SoundSpecifier? sound = null, PopupType? popup = null, bool needsQueen = false, CMUAnnouncementOverlay? overlay = null)
    {
        base.Announce(source, filter, message, wrapped, sound, popup, needsQueen, overlay);

        if (needsQueen)
        {
            if (Hive.GetHive(source) is { } sourceHive)
            {
                if (!Hive.HasHiveQueen(sourceHive))
                    return;
            }
            else
            {
                return;
            }
        }

        filter.AddWhereAttachedEntity(HasComp<GhostComponent>);

        if (source.IsValid())
            _adminLogs.Add(LogType.RMCXenoAnnounce, $"{ToPrettyString(source):source} xeno announced message: {message}");

        // RMC14: the Queen's words carry their own overlay; other queen notices fall back to the Queen card.
        if (overlay == null && source.IsValid() && IsQueenAnnouncementSource(source))
            overlay = new CMUAnnouncementOverlay(QueenAnnouncementOverlay, message, source);

        _chat.ChatMessageToManyFiltered(filter, ChatChannel.Radio, message, wrapped, source, false, true, null, hidePopup: true, backgroundColorOverride: AnnouncementBackground, accentColorOverride: AnnouncementAccent);
        _audio.PlayGlobal(sound, filter, true);
        _announcementOverlay.Show(overlay, filter); // RMC14

        if (popup == null)
            return;

        foreach (var session in filter.Recipients)
        {
            if (session.AttachedEntity is { } recipient)
                _popup.PopupEntity(message, recipient, recipient, popup.Value);
        }
    }

    private bool IsQueenAnnouncementSource(EntityUid source)
    {
        return HasComp<XenoWordQueenComponent>(source) ||
               HasComp<XenoEvolutionGranterComponent>(source);
    }
}

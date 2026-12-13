using Content.Shared._RMC14.Announce;
using Content.Shared._RMC14.Marines.Announce;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Ghost.Components;
using Robust.Shared.Audio;
using Robust.Shared.Player;
using Robust.Shared.Utility;
using Content.Shared.CMU14.Announce.Overlay;

// ReSharper disable CheckNamespace
namespace Content.Server._RMC14.Marines;

public sealed partial class MarineAnnounceSystem
{
    protected override void AnnounceToGroup(EntityUid sender, string message, string name, CMUGroupAnnouncerComponent group)
    {
        var wrapped = Loc.GetString("cmu-announcement-group-signed",
            ("header", Loc.GetString(group.Header)),
            ("color", group.Color.ToHex()),
            ("textColor", group.TextColor.ToHex()),
            ("message", FormattedMessage.EscapeText(message)),
            ("name", FormattedMessage.EscapeText(name)));

        var filter = Filter.Empty().AddWhereAttachedEntity(e =>
            HasComp<GhostComponent>(e) ||
            TryComp(e, out CMUAnnouncementGroupMemberComponent? member) && member.Groups.Contains(group.Group) &&
            (group.Net is not { } net || CanHearAnnouncement(e, net)) || // heard through a headset on the group's net
            group.Net is { } groupNet && IsEavesdropping(e, groupNet)); // or by an outsider through a captured one

        _chatManager.ChatMessageToManyFiltered(filter, ChatChannel.Radio, wrapped, wrapped, default, false, true, null);
        if (group.Sound != null)
            _audio.PlayGlobal(group.Sound, filter, true, AudioParams.Default.WithVolume(-2f));

        if (group.Preset is { } preset)
            _announcementOverlay.Show(new CMUAnnouncementOverlay(preset, message, sender, name), filter);

        _adminLogs.Add(LogType.RMCMarineAnnounce, $"{ToPrettyString(sender):source} announced to the {group.Group} group: {message}");
    }
}

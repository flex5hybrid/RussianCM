using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.Chat.Managers;
using Content.Shared.Administration;
using Content.Shared.Chat;
using Content.Shared.CMU14.Administration;
using Content.Shared.Database;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Administration;

public sealed class CMULocalLoocMuteSystem : EntitySystem
{
    [Dependency] private readonly IAdminManager _adminManager = default!;
    [Dependency] private readonly IAdminLogManager _adminLogger = default!;
    [Dependency] private readonly IChatManager _chatManager = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private static readonly TimeSpan LocalLoocMuteDuration = TimeSpan.FromMinutes(5);
    private readonly Dictionary<NetUserId, TimeSpan> _localLoocMuteExpiry = new();

    public override void Initialize()
    {
        SubscribeNetworkEvent<CMULocalLoocMuteEvent>(OnLocalLoocMute);
        SubscribeLocalEvent<InGameOocMessageAttemptEvent>(OnChatAttempt);
    }

    private void OnLocalLoocMute(CMULocalLoocMuteEvent ev, EntitySessionEventArgs args)
    {
        var admin = args.SenderSession;
        if (!_adminManager.HasAdminFlag(admin, AdminFlags.Ban) || admin.AttachedEntity is not { } viewer)
            return;

        var now = _timing.RealTime;
        foreach (var (user, _) in _localLoocMuteExpiry.Where(entry => entry.Value <= now).ToArray())
            _localLoocMuteExpiry.Remove(user);

        var count = 0;
        foreach (var player in _playerManager.Sessions)
        {
            if (player == admin || !ev.Players.Contains(player.UserId) || player.AttachedEntity is not { } target)
                continue;

            // The client knows its viewport. Bound its selection to the server's subscribed viewpoints.
            var position = _transform.GetMapCoordinates(target);
            if (!NearView(viewer, position) && !admin.ViewSubscriptions.Any(view => NearView(view, position)))
                continue;

            _localLoocMuteExpiry[player.UserId] = now + LocalLoocMuteDuration;
            _chatManager.DispatchServerMessage(player, Loc.GetString("cmu-local-looc-mute-notice"));
            _adminLogger.Add(LogType.AdminCommands, LogImpact.Medium,
                $"{admin:Player} locally muted LOOC for {player:Player} for five minutes");
            count++;
        }

        _chatManager.DispatchServerMessage(admin, Loc.GetString("cmu-local-looc-mute-result", ("count", count)));
    }

    private bool NearView(EntityUid view, MapCoordinates target)
    {
        if (!TryComp(view, out TransformComponent? xform) || target.MapId == MapId.Nullspace)
            return false;

        var origin = _transform.GetMapCoordinates(view, xform);
        var range = _config.GetCVar(CVars.NetMaxUpdateRange);
        if (TryComp(view, out EyeComponent? eye))
        {
            origin = origin.Offset(eye.Offset);
            range *= eye.PvsScale;
        }
        return origin.InRange(target, range);
    }

    internal TimeSpan Remaining(NetUserId user, TimeSpan now)
    {
        return _localLoocMuteExpiry.TryGetValue(user, out var expiry) && expiry > now
            ? expiry - now
            : TimeSpan.Zero;
    }

    private void OnChatAttempt(ref InGameOocMessageAttemptEvent args)
    {
        if (args.Type != InGameOOCChatType.Looc || args.Cancelled)
            return;

        var remaining = Remaining(args.Session.UserId, _timing.RealTime);
        if (remaining <= TimeSpan.Zero)
            return;

        args.Cancelled = true;
        _chatManager.DispatchServerMessage(args.Session, Loc.GetString("cmu-local-looc-mute-remaining",
            ("seconds", (int) Math.Ceiling(remaining.TotalSeconds))), suppressLog: true);
    }
}

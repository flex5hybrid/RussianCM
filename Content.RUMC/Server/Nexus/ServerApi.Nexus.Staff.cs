using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    private readonly byte[] _nexusDutySalt = RandomNumberGenerator.GetBytes(32);

    internal string NexusDutyKey(NetUserId user)
        => Convert.ToHexString(HMACSHA256.HashData(_nexusDutySalt, user.UserId.ToByteArray()).AsSpan(0, 16));

    private bool NexusActorMatches(NexusIdentity actor, string? expected)
        => expected == null || expected == NexusDutyKey(new NetUserId(actor.PlayerId));

    // A single snapshot for drawing the menu. Every route still checks its own permission.
    internal async Task<object> NexusSessionAsync(NetUserId user, CancellationToken cancel)
    {
        var staff = await ResolveNexusStaffAsync(user, AdminFlags.None, cancel);
        bool Allows(AdminFlags required) => staff?.Data.HasFlag(required) == true;
        var actorKey = NexusDutyKey(user);

        return new
        {
            instance = _nexusInstance,
            actorKey,
            watchKey = NexusWatchKey(user),
            dutyKey = Allows(AdminFlags.Adminhelp) ? actorKey : null,
            access = new
            {
                tickets = Allows(AdminFlags.Adminhelp),
                profiles = Allows(AdminFlags.ViewNotes),
                notesWrite = Allows(AdminFlags.EditNotes),
                penalties = Allows(AdminFlags.Ban),
                logs = Allows(AdminFlags.Logs | AdminFlags.Pii),
                metrics = Allows(AdminFlags.Adminhelp | AdminFlags.Admin),
            },
        };
    }

    internal async Task<NexusStaffAccess?> NexusStaffAsync(NexusIdentity actor, AdminFlags required,
        CancellationToken cancel = default)
    {
        if (await _db.GetNexusIdentityByDiscord(actor.DiscordId, cancel) != actor)
            return null;

        return await ResolveNexusStaffAsync(new NetUserId(actor.PlayerId), required, cancel);
    }

    private async Task<NexusStaffAccess?> ResolveNexusStaffAsync(NetUserId user, AdminFlags required,
        CancellationToken cancel)
    {
        var stored = await _db.GetAdminDataForAsync(user, cancel);
        if (stored == null)
            return null;

        var persisted = AdminManager.GetStoredAdminFlags(stored);
        if (!NexusCanUseStoredAdmin(stored.Suspended, stored.Deadminned, persisted, required))
            return null;

        var player = await _db.GetPlayerRecordByUserId(user, cancel);
        if (player == null)
            return null;

        return await RunOnMainThread<NexusStaffAccess?>(() =>
        {
            if (_playerManager.TryGetSessionById(user, out var session))
            {
                if (_adminManager.GetAdminData(session) is not {} current || !current.HasFlag(required))
                    return null;

                return new NexusStaffAccess(user, session.Name, new AdminData
                {
                    Active = true,
                    Flags = current.Flags & persisted,
                    Title = current.Title,
                }, session);
            }

            var title = stored.Title != null && _config.GetCVar(CCVars.AdminUseCustomNamesAdminRank)
                ? stored.Title
                : stored.AdminRank?.Name;
            return new NexusStaffAccess(user, player.LastSeenUserName, new AdminData
            {
                Active = true,
                Flags = persisted,
                Title = title,
            }, null);
        });
    }

    internal static bool NexusCanUseStoredAdmin(bool suspended, bool deadminned, AdminFlags persisted, AdminFlags required)
        => !suspended && !deadminned && (persisted & required) == required;

    internal sealed record NexusStaffAccess(NetUserId UserId, string Name, AdminData Data, ICommonSession? Session);
}

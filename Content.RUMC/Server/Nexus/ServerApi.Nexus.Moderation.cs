using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration.Managers;
using Content.Server.Administration.Notes;
using Content.Server.Database;
using Content.Shared.Administration;
using Content.Shared.Database;
using Content.Shared.Roles;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    [Dependency] private IAdminNotesManager _nexusNotes = default!;
    private readonly Dictionary<Guid, (Guid Actor, NexusModerationRequest Request, Task<HttpStatusCode> Result)> _nexusModeration = new();
    private readonly HashSet<Guid> _nexusModerationInFlight = new();

    internal sealed record NexusModerationMenu(
        [property: JsonPropertyName("notes")] bool Notes, [property: JsonPropertyName("bans")] bool Bans);

    private bool NexusTargetIsAdmin(NetUserId user, bool persisted)
        => persisted || _playerManager.TryGetSessionById(user, out var session) &&
            _adminManager.GetAdminData(session, includeDeAdmin: true) != null;

    internal async Task<NexusModerationMenu> NexusModerationMenuAsync(NexusStaffAccess staff, NetUserId target,
        CancellationToken cancel)
    {
        if (staff.UserId == target)
            return new(false, false);

        var notes = staff.Data.HasFlag(AdminFlags.EditNotes);
        var bans = staff.Data.HasFlag(AdminFlags.Ban);
        if ((!notes && !bans) || staff.Data.HasFlag(AdminFlags.Permissions))
            return new(notes, bans);

        var persisted = await _db.GetAdminDataForAsync(target, cancel) != null;
        var isAdmin = await RunOnMainThread(() => NexusTargetIsAdmin(target, persisted));
        return isAdmin ? new(false, false) : new(notes, bans);
    }

    internal static bool NexusSingleBan(BanDef ban, NetUserId user, DateTimeOffset now)
        => BanManager.NexusBanActive(ban, now) && ban.UserIds.Length == 1 && ban.UserIds[0] == user &&
           ban.Addresses.IsEmpty && ban.HWIds.IsEmpty;

    internal static string NexusBanVersion(BanDef ban)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            ban.Id, ban.Type, ban.Reason, ban.Severity, issued = ban.BanTime.UtcTicks, until = ban.ExpirationTime?.UtcTicks,
            revoked = ban.Unban != null, roles = ban.Roles?.Select(role => role.RoleId).Order(StringComparer.Ordinal),
        })).AsSpan(0, 16));

    private async Task NexusModerateAsync(IStatusHandlerContext context, NexusIdentity actor, CancellationToken cancel)
    {
        if (context.RequestMethod != HttpMethod.Post)
        {
            await context.RespondErrorAsync(HttpStatusCode.MethodNotAllowed);
            return;
        }

        var buffer = new byte[16_385];
        var size = 0;
        while (size < buffer.Length)
        {
            var read = await context.RequestBody.ReadAsync(buffer.AsMemory(size), cancel);
            if (read == 0)
                break;
            size += read;
        }

        NexusModerationRequest? request = null;
        if (size < buffer.Length)
        {
            try
            {
                request = JsonSerializer.Deserialize<NexusModerationRequest>(buffer.AsSpan(0, size), NexusInput);
            }
            catch (JsonException)
            {
                // Missing or invalid bodies get the same bounded response.
            }
        }

        if (request != null && !NexusActorMatches(actor, request.ExpectedActor))
        {
            await context.RespondErrorAsync(HttpStatusCode.Conflict);
            return;
        }

        if (request is not { Confirmed: true } || request.Player == actor.PlayerId ||
            request.OperationId == Guid.Empty || request.Instance != _nexusInstance ||
            request.Player != Guid.Empty && !string.IsNullOrWhiteSpace(request.Target) ||
            request.Reason is not { Length: > 0 and <= 1000 } || request.Reason.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(request.Reason) || request.Minutes is < 0 or > 525600)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        if (request.Player == Guid.Empty)
        {
            var scope = NexusModerationPermission(request.Action);
            if (scope == AdminFlags.None)
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            if (await NexusStaffAsync(actor, scope, cancel) == null)
            {
                await context.RespondErrorAsync(HttpStatusCode.Forbidden);
                return;
            }

            if (await ResolveNexusPlayerAsync(context, request.Target, cancel) is not {} player)
                return;
            if (player == actor.PlayerId)
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            request = request with { Player = player, Target = null };
        }

        var pending = await RunOnMainThread<Task<HttpStatusCode>>(() => AcceptModeration(actor, request));
        var result = await pending;
        await context.RespondJsonAsync(new { operation = request.OperationId, result = result.ToString() }, result);
    }

    internal async Task<HttpStatusCode> AcceptModeration(NexusIdentity actor, NexusModerationRequest request)
    {
        if (!NexusActorMatches(actor, request.ExpectedActor))
            return HttpStatusCode.Conflict;

        var scope = NexusModerationPermission(request.Action);
        if (scope == AdminFlags.None)
            return HttpStatusCode.BadRequest;
        if (await NexusStaffAsync(actor, scope) == null)
            return HttpStatusCode.Forbidden;

        if (_nexusModeration.TryGetValue(request.OperationId, out var old))
            return old.Actor == actor.PlayerId && old.Request == request ? await old.Result : HttpStatusCode.Conflict;
        if (_nexusModeration.Count >= 4096)
            return HttpStatusCode.TooManyRequests;

        if (!_nexusModerationInFlight.Add(request.Player))
            return HttpStatusCode.Conflict;

        var task = ApplyTrackedModeration(actor, request, scope);
        _nexusModeration.Add(request.OperationId, (actor.PlayerId, request, task));
        return await task;
    }

    private async Task<HttpStatusCode> ApplyTrackedModeration(NexusIdentity actor, NexusModerationRequest request, AdminFlags scope)
    {
        try
        {
            return await ApplyModeration(actor, request, scope);
        }
        finally
        {
            _nexusModerationInFlight.Remove(request.Player);
        }
    }

    private async Task<HttpStatusCode> ApplyModeration(NexusIdentity actor, NexusModerationRequest request, AdminFlags scope)
    {
        var user = new NetUserId(request.Player);
        var identity = await _db.GetPlayerRecordByUserId(user);
        var targetAdmin = await _db.GetAdminDataForAsync(user);
        if (identity == null)
            return HttpStatusCode.NotFound;
        if (await NexusStaffAsync(actor, scope) is not {} admin)
            return HttpStatusCode.Forbidden;
        var modifiesAdmin = NexusTargetIsAdmin(user, targetAdmin != null);
        var required = modifiesAdmin ? scope | AdminFlags.Permissions : scope;
        if (!admin.Data.HasFlag(required))
            return HttpStatusCode.Forbidden;

        var reason = request.Reason.Trim();
        var before = "new";
        switch (request.Action)
        {
            case "add-note":
                await _nexusNotes.AddAdminRemark(admin.UserId, admin.Name, request.Player, NoteType.Note, reason, NoteSeverity.None, true, null);
                break;
            case "edit-note":
            case "archive-note":
                var note = await _db.GetAdminNote(request.Id);
                if (note is not { Deleted: false } || note.Player?.UserId.UserId != request.Player)
                    return HttpStatusCode.NotFound;
                if ((note.LastEditedAt ?? note.CreatedAt) != request.Revision)
                    return HttpStatusCode.Conflict;
                if (await NexusStaffAsync(actor, required) == null)
                    return HttpStatusCode.Forbidden;
                before = $"note={note.Id} revision={(note.LastEditedAt ?? note.CreatedAt):O}";
                if (request.Action == "archive-note")
                    await _nexusNotes.DeleteAdminRemark(note.Id, NoteType.Note, admin.UserId, admin.Name);
                else
                    await _nexusNotes.ModifyAdminRemark(note.Id, NoteType.Note, admin.UserId, admin.Name, reason, note.Severity,
                        note.Secret, note.ExpirationTime?.UtcDateTime);
                break;
            case "server-ban":
            case "role-ban":
                CreateBanInfo ban;
                if (request.Action == "role-ban")
                {
                    if (request.Role is not { Length: > 0 and <= 100 } ||
                        !_prototypeManager.TryIndex<JobPrototype>(request.Role, out var job) || job.Abstract)
                        return HttpStatusCode.BadRequest;

                    ban = new CreateRoleBanInfo(reason).AddJob(new ProtoId<JobPrototype>(job.ID));
                }
                else
                    ban = new CreateServerBanInfo(reason);

                ban.AddUser(user, identity.LastSeenUserName).WithBanningAdmin(admin.UserId);
                if (request.Minutes > 0)
                    ban.WithMinutes(request.Minutes);
                if (ban is CreateRoleBanInfo role)
                    await _bans.CreateRoleBanAsync(role);
                else
                    await _bans.CreateServerBanAsync((CreateServerBanInfo) ban);
                break;
            case "edit-ban":
            case "pardon":
                if (await NexusStaffAsync(actor, required) == null)
                    return HttpStatusCode.Forbidden;
                var old = await _db.GetBanAsync(request.Id);
                if (old == null || !old.UserIds.Contains(user))
                    return HttpStatusCode.NotFound;
                var now = DateTimeOffset.UtcNow;
                if (!NexusSingleBan(old, user, now) ||
                    request.ExpectedVersion != null && request.ExpectedVersion != NexusBanVersion(old))
                    return HttpStatusCode.Conflict;
                before = $"ban={request.Id} expiry={old.ExpirationTime:O}";
                if (request.Action == "pardon")
                {
                    if (old.Type == BanType.Role)
                        await _bans.PardonRoleBan(request.Id, admin.UserId, now);
                    else
                        await _db.AddUnbanAsync(new UnbanDef(request.Id, admin.UserId, now));
                }
                else
                {
                    var expire = request.Minutes > 0 ? now.AddMinutes(request.Minutes) : (DateTimeOffset?) null;
                    await _db.EditBan(request.Id, reason, old.Severity, expire, admin.UserId, now);
                    if (old.Type == BanType.Role)
                        await _bans.RefreshRoleBanAsync(user, request.Id);
                }
                break;
        }

        AuditNexus(actor, request.Action, $"{request.Player:D} operation={request.OperationId:D} previous={before} result=updated");
        return HttpStatusCode.OK;
    }

    private static AdminFlags NexusModerationPermission(string? action) => action switch
    {
        "add-note" or "edit-note" or "archive-note" => AdminFlags.EditNotes,
        "server-ban" or "role-ban" or "edit-ban" or "pardon" => AdminFlags.Ban,
        _ => AdminFlags.None,
    };

    internal sealed record NexusModerationRequest(Guid Instance, Guid OperationId, Guid Player,
        string Action, string Reason, bool Confirmed, int Id, string? Role, int Minutes, DateTimeOffset? Revision,
        string? Target = null, string? ExpectedVersion = null, string? ExpectedActor = null);
}

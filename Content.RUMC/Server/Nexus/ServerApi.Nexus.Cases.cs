using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration.Managers;
using Content.Server.Players.JobWhitelist;
using Content.Shared._RuCM.Kaban;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.Database;
using Content.Shared.Roles;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    [Dependency] private JobWhitelistManager _caseWhitelist = default!;

    private async Task NexusCasesAsync(IStatusHandlerContext context, NexusIdentity actor, CancellationToken cancel)
    {
        if (_portalResources.UserData.RootDir is not { } root)
        {
            await context.RespondErrorAsync(HttpStatusCode.ServiceUnavailable);
            return;
        }

        var store = new NexusCaseStore(root);
        var path = context.Url.AbsolutePath;
        var write = path == "/nexus/v1/cases/action";
        if (context.RequestMethod != (write ? HttpMethod.Post : HttpMethod.Get))
        {
            await context.RespondErrorAsync(HttpStatusCode.MethodNotAllowed);
            return;
        }

        if (write)
        {
            var request = await ReadNexusCaseRequest(context, cancel);
            var result = request == null
                ? new NexusCaseResult(HttpStatusCode.BadRequest, "input")
                : await NexusCaseActionAsync(store, actor, request, cancel);
            AuditNexus(actor, "cases.write", $"id={result.Id} operation={request?.OperationId} result={result.Code}");
            await context.RespondJsonAsync(new { id = result.Id, code = result.Code }, result.Status);
            return;
        }

        var staff = path == "/nexus/v1/staff/cases";
        var query = System.Web.HttpUtility.ParseQueryString(context.Url.Query);
        var filter = query["filter"] ?? (staff ? "open" : "all");
        if (filter is not ("open" or "approved" or "closed" or "all") ||
            !int.TryParse(query["id"] ?? "0", NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            !int.TryParse(query["page"] ?? "0", NumberStyles.None, CultureInfo.InvariantCulture, out var page) ||
            page > 100000)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        if (staff && await NexusStaffAsync(actor, AdminFlags.Ban, cancel) == null)
        {
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }

        var cases = await store.Read(staff ? null : actor.PlayerId, id, page, filter, cancel);
        if (id > 0 && cases.Count == 0)
        {
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
            return;
        }

        var first = cases.FirstOrDefault();
        var review = false;
        var verify = false;
        string? reason = null;
        if (id > 0 && staff && first != null)
        {
            if (await NexusStaffAsync(actor, AdminFlags.Ban, cancel) is { } reviewer)
                review = (await NexusModerationMenuAsync(reviewer, new NetUserId(first.Target.Player), cancel)).Bans;
            if (first.Target.Ban > 0 || first.Status is "approved" or "applying")
            {
                var state = await NexusCaseState(first.Target, cancel);
                reason = state.Reason;
                verify = state.Verified != null;
                cases[0] = first with { Target = first.Target with { CanApply = review && state.CanApply } };
            }
        }

        if (await _db.GetNexusIdentityByDiscord(actor.DiscordId, cancel) != actor ||
            staff && await NexusStaffAsync(actor, AdminFlags.Ban, cancel) == null)
        {
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }

        AuditNexus(actor, staff ? "cases.review" : "cases.self", $"id={id} page={page}");
        await context.RespondJsonAsync(new
        {
            instance = _nexusInstance, filter, more = cases.Count > 5, review, reason, verify,
            cases = cases.Take(5).Select(entry => NexusCaseView(entry, staff)),
        });
    }

    internal static object NexusCaseView(NexusCase entry, bool staff) => new
    {
        id = entry.Id, version = entry.Version, status = entry.Status, updated = entry.Updated,
        subject = entry.Target.Subject, account = staff ? entry.Target.Account : null,
        player = staff ? (Guid?) entry.Target.Player : null, kind = entry.Target.Role == null ? "appeal" : "role",
        canApply = staff && entry.Target.CanApply, govforTraining = entry.Target.GovforTraining,
        history = entry.History.Select(line => new { action = line.Action, text = line.Text, time = line.Time }),
    };

    private static async Task<NexusCaseRequest?> ReadNexusCaseRequest(IStatusHandlerContext context, CancellationToken cancel)
    {
        var buffer = new byte[16385];
        var size = 0;
        while (size < buffer.Length)
        {
            var read = await context.RequestBody.ReadAsync(buffer.AsMemory(size), cancel);
            if (read == 0)
                break;
            size += read;
        }
        if (size == buffer.Length)
            return null;
        try
        {
            return JsonSerializer.Deserialize<NexusCaseRequest>(buffer.AsSpan(0, size), NexusInput);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal async Task<NexusCaseResult> NexusCaseActionAsync(NexusCaseStore store, NexusIdentity actor,
        NexusCaseRequest request, CancellationToken cancel = default)
    {
        if (!request.Valid)
            return new(HttpStatusCode.BadRequest, "input");
        if (request.Instance != _nexusInstance || string.IsNullOrEmpty(request.ExpectedActor) ||
            !NexusActorMatches(actor, request.ExpectedActor))
            return new(HttpStatusCode.Conflict, "identity");
        if (await _db.GetNexusIdentityByDiscord(actor.DiscordId, cancel) != actor)
            return new(HttpStatusCode.Forbidden, "denied");

        NexusCaseTarget? target = null;
        NexusCaseResolution? verified = null;
        if (request.Create)
        {
            var player = new NetUserId(actor.PlayerId);
            var account = await _db.GetPlayerRecordByUserId(player, cancel);
            if (account == null)
                return new(HttpStatusCode.NotFound, "missing");
            if (request.Role is { } role)
            {
                target = await NexusApplicationTarget(actor.PlayerId, account.LastSeenUserName, role);
                if (target == null)
                    return new(HttpStatusCode.BadRequest, "role");
                if (await NexusHasRoleAccessAsync(actor.PlayerId, role, cancel))
                    return new(HttpStatusCode.Conflict, "allowed");
            }
            else
            {
                var ban = await _db.GetBanAsync(request.Ban);
                if (ban == null || !ban.UserIds.Contains(player))
                    return new(HttpStatusCode.NotFound, "missing");
                var now = DateTimeOffset.UtcNow;
                if (!BanManager.NexusBanActive(ban, now))
                    return new(HttpStatusCode.Conflict, "inactive");
                var kind = ban.Type == BanType.Role ? "Ограничение роли" : "Блокировка на сервере";
                target = new(actor.PlayerId, account.LastSeenUserName, $"{kind} №{request.Ban}",
                    Ban: request.Ban, BanVersion: NexusBanVersion(ban), CanApply: NexusSingleBan(ban, player, now));
            }
        }
        else if (request.Staff)
        {
            if (await NexusStaffAsync(actor, AdminFlags.Ban, cancel) is not { } staff)
                return new(HttpStatusCode.Forbidden, "denied");
            var current = (await store.Read(null, request.Id, 0, "all", cancel)).SingleOrDefault();
            if (current == null)
                return new(HttpStatusCode.NotFound, "missing");
            target = current.Target;
            if (!(await NexusModerationMenuAsync(staff, new NetUserId(target.Player), cancel)).Bans)
                return new(HttpStatusCode.Forbidden, "denied");
            if (request.Action is "case-check" or "case-apply")
            {
                var state = await NexusCaseState(target, cancel);
                verified = state.Verified;
                if (request.Action == "case-apply" && !state.CanApply)
                    return new(HttpStatusCode.Conflict, verified == null ? "manual" : "verify");
                if (request.Action == "case-check" && verified == null)
                    return new(HttpStatusCode.Conflict, "unchanged");
            }
        }

        if (await _db.GetNexusIdentityByDiscord(actor.DiscordId, cancel) != actor ||
            request.Staff && await NexusStaffAsync(actor, AdminFlags.Ban, cancel) == null)
            return new(HttpStatusCode.Forbidden, "denied");
        var result = await store.Change(actor.PlayerId, request, target, cancel, verified);
        if (request.Action != "case-apply" || result.Status != HttpStatusCode.OK || result.Replay)
            return result;

        // No SQLite transaction spans the external write. Never retry automatically after an ambiguous outcome.
        AuditNexus(actor, "cases.apply", $"id={result.Id} operation={request.OperationId:D}");
        var applied = await ApplyNexusCase(actor, request, target!);
        await store.Complete(actor.PlayerId, result.Id, request.Version + 1, applied == HttpStatusCode.OK);
        return new(applied, applied == HttpStatusCode.OK ? "applied" : "manual", result.Id);
    }

    private Task<NexusCaseTarget?> NexusApplicationTarget(Guid player, string account, string role) =>
        RunOnMainThread<NexusCaseTarget?>(() =>
            _config.GetCVar(CCVars.GameRoleWhitelist) && _prototypeManager.TryIndex<JobPrototype>(role, out var job) &&
            NexusCanApplyForRole(job)
                ? new NexusCaseTarget(player, account, KabanJobCatalog.DisplayName(job), Role: role,
                    GovforTraining: job.RoundSide == RoundJobSide.Govfor && !job.IsSynthetic)
                : null);

    private async Task<(bool CanApply, NexusCaseResolution? Verified, string? Reason)> NexusCaseState(
        NexusCaseTarget target, CancellationToken cancel)
    {
        if (target.Role is { } role)
        {
            if (await _db.IsJobWhitelisted(target.Player, new ProtoId<JobPrototype>(role), cancel))
                return (false, NexusCaseResolution.Applied, null);
            if (await NexusApplicationTarget(target.Player, target.Account, role) == null)
                return (false, null, null);
            if (await NexusHasRoleAccessAsync(target.Player, role, cancel))
                return (false, NexusCaseResolution.Available, null);
            return (true, null, null);
        }
        var ban = await _db.GetBanAsync(target.Ban);
        var player = new NetUserId(target.Player);
        if (ban == null || !ban.UserIds.Contains(player))
            return (false, null, null);
        var now = DateTimeOffset.UtcNow;
        if (ban.Unban != null)
            return (false, NexusCaseResolution.Applied, ban.Reason);
        if (!BanManager.NexusBanActive(ban, now))
            return (false, NexusCaseResolution.Expired, ban.Reason);
        return (target.CanApply && NexusSingleBan(ban, player, now) &&
            NexusBanVersion(ban) == target.BanVersion, null, ban.Reason);
    }

    private async Task<HttpStatusCode> ApplyNexusCase(NexusIdentity actor, NexusCaseRequest request, NexusCaseTarget target)
    {
        if (target.Role is not { } role)
        {
            var pardon = new NexusModerationRequest(request.Instance, request.OperationId, target.Player, "pardon",
                request.Text, true, target.Ban, null, 0, null, ExpectedVersion: target.BanVersion,
                ExpectedActor: request.ExpectedActor);
            var operation = await RunOnMainThread<Task<HttpStatusCode>>(() => AcceptModeration(actor, pardon));
            return await operation;
        }

        if (await NexusApplicationTarget(target.Player, target.Account, role) == null ||
            await NexusHasRoleAccessAsync(target.Player, role))
            return HttpStatusCode.Conflict;
        var user = new NetUserId(target.Player);
        if (await NexusStaffAsync(actor, AdminFlags.Ban) is not { } staff ||
            !(await NexusModerationMenuAsync(staff, user, default)).Bans)
            return HttpStatusCode.Forbidden;
        var grant = await RunOnMainThread<Task<bool>>(() => _caseWhitelist.GrantNexusJobAsync(user, new ProtoId<JobPrototype>(role)));
        return await grant ? HttpStatusCode.OK : HttpStatusCode.Conflict;
    }
}

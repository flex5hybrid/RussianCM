using System.Collections.Immutable;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration.Systems;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    // No channel, sender, sound or staff-only switches can be supplied by the caller.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record NexusPlayerReplyRequest(Guid Instance, [property: JsonRequired] int Round,
        [property: JsonRequired] int Id, Guid OperationId, string ExpectedActor, string ExpectedVersion, string Text);

    internal sealed record NexusPlayerReplyResult(HttpStatusCode Status, int Id = 0, int Round = 0,
        bool Opened = false, string? Version = null, bool StaffOnline = false);

    private readonly Dictionary<Guid, (NexusIdentity Actor, string Digest, Task<NexusPlayerReplyResult> Result)>
        _nexusPlayerReplies = new();
    private int _nexusPlayerReplyRound = -1;

    internal async Task<object> NexusPersonalTicketAsync(NetUserId user, int offset, CancellationToken cancel)
    {
        var account = await _db.GetPlayerRecordByUserId(user, cancel);
        var blocked = account == null ? "unavailable" : await NexusPlayerBannedAsync(account) ? "server-ban" : null;
        return await RunOnMainThread(() => NexusPersonalTicket(user, offset, blocked));
    }

    // Use the game's active server-ban lookup and exemptions. Offline we only know the last recorded identifiers.
    private async Task<bool> NexusPlayerBannedAsync(PlayerRecord account)
    {
        ImmutableArray<byte>? legacy = account.HWId is { Type: HwidType.Legacy } old &&
            _config.GetCVar(CCVars.BanHardwareIds) ? old.Hwid : null;
        return await _db.GetBanAsync(account.LastSeenAddress, account.UserId, legacy,
            account.HWId is { Type: HwidType.Modern } current ? [current.Hwid] : null) != null;
    }

    private async Task NexusPlayerReplyAsync(IStatusHandlerContext context, NexusIdentity actor, CancellationToken cancel)
    {
        var buffer = new byte[16_385];
        var size = await context.RequestBody.ReadAtLeastAsync(buffer, buffer.Length, false, cancel);
        NexusPlayerReplyRequest? request = null;
        if (size < buffer.Length)
        {
            try
            {
                request = JsonSerializer.Deserialize<NexusPlayerReplyRequest>(buffer.AsSpan(0, size), NexusInput);
            }
            catch (JsonException)
            {
                // Never echo untrusted text or parsing details.
            }
        }
        if (request == null)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        var pending = await RunOnMainThread<Task<NexusPlayerReplyResult>>(() => StartNexusPlayerReply(actor, request, cancel));
        var result = await pending;
        if (result.Status != HttpStatusCode.OK)
        {
            await context.RespondErrorAsync(result.Status);
            return;
        }

        await context.RespondJsonAsync(new
        {
            id = result.Id, round = result.Round, opened = result.Opened, version = result.Version,
            staffOnline = result.StaffOnline,
        });
    }

    internal Task<NexusPlayerReplyResult> StartNexusPlayerReply(NexusIdentity actor, NexusPlayerReplyRequest request,
        CancellationToken cancel = default)
    {
        if (request.OperationId == Guid.Empty || request.Id < 0 || actor.PlayerId == Guid.Empty ||
            string.IsNullOrEmpty(request.ExpectedActor) || string.IsNullOrEmpty(request.ExpectedVersion) ||
            request.Text is not { Length: > 0 and <= 1000 } || string.IsNullOrWhiteSpace(request.Text) ||
            request.Text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
            return Reject(HttpStatusCode.BadRequest);

        var round = _entityManager.System<GameTicker>().RoundId;
        if (request.Instance != _nexusInstance || request.Round != round || !NexusActorMatches(actor, request.ExpectedActor))
            return Reject(HttpStatusCode.Conflict);
        if (_nexusPlayerReplyRound != round)
        {
            _nexusPlayerReplyRound = round;
            _nexusPlayerReplies.Clear();
        }

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        if (_nexusPlayerReplies.TryGetValue(request.OperationId, out var replay))
            return replay.Actor == actor && replay.Digest == digest ? replay.Result : Reject(HttpStatusCode.Conflict);

        var user = new NetUserId(actor.PlayerId);
        var tickets = _entityManager.System<CMUTicketSystem>();
        if (!Current())
            return Reject(HttpStatusCode.Conflict);
        var bwoink = _entityManager.System<BwoinkSystem>();
        if (_config.GetCVar(CCVars.AhelpRateLimitCount) <= 0)
            return Reject(HttpStatusCode.Forbidden);
        if (_nexusPlayerReplies.Count >= 4096 || !bwoink.AllowNexusPlayerReply(user, round))
            return Reject(HttpStatusCode.TooManyRequests);

        var task = Send();
        _nexusPlayerReplies.Add(request.OperationId, (actor, digest, task));
        return task;

        static Task<NexusPlayerReplyResult> Reject(HttpStatusCode code) => Task.FromResult(new NexusPlayerReplyResult(code));

        bool Current()
        {
            var ticket = tickets.GetTicket(user);
            return _entityManager.System<GameTicker>().RoundId == round && (ticket?.Id ?? 0) == request.Id &&
                   (ticket == null ? "0" : tickets.NexusActivity(ticket).Version) == request.ExpectedVersion;
        }

        async Task<NexusPlayerReplyResult> Send()
        {
            var account = await _db.GetPlayerRecordByUserId(user, cancel);
            if (account == null || await NexusPlayerBannedAsync(account))
                return new(HttpStatusCode.Forbidden);
            if (!Current())
                return new(HttpStatusCode.Conflict);

            var text = request.Text.Trim();
            var lines = await bwoink.FormatNexusPlayerReply(user, account.LastSeenUserName, text);
            if (await _db.GetNexusIdentityByDiscord(actor.DiscordId, cancel) != actor || !Current())
                return new(HttpStatusCode.Conflict);

            cancel.ThrowIfCancellationRequested();
            var staffOnline = bwoink.DeliverNexusPlayerReply(user, account.LastSeenUserName, text, lines);
            var ticket = tickets.GetTicket(user)!;
            AuditNexus(actor, "ticket.self.reply", $"{round}/{ticket.Id}/{request.OperationId:D}");
            return new(HttpStatusCode.OK, ticket.Id, round, ticket.Id != request.Id,
                tickets.NexusActivity(ticket).Version, staffOnline);
        }
    }
}

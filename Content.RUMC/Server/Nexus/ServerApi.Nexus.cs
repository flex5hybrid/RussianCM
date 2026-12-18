using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server._RuMC14.Nexus;
using Content.Server.Administration.Managers;
using Content.Server.Administration.Systems;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Database;
using Microsoft.Extensions.Primitives;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    private readonly Guid _nexusInstance = Guid.NewGuid();
    internal Guid NexusInstance => _nexusInstance;
    internal NexusForumAccess? ForumAccess { get; private set; }
    internal volatile NexusForumFeed? ForumFeed;
    private readonly SemaphoreSlim _nexusRequests = new(4);
    private const int NexusPageSize = 25;
    private static readonly JsonSerializerOptions NexusInput = new() { PropertyNameCaseInsensitive = true };
    private readonly Dictionary<Guid, (Guid Actor, NexusTicketRequest Request, Task<NexusTicketResult> Result)> _nexusTicketRequests = new();
    private int _nexusTicketRound = -1;

    internal static HttpStatusCode AuthorizeNexusRequest(string path, HttpMethod method,
        IReadOnlyDictionary<string, StringValues> headers, byte[] digest, NexusForumAccess? forumAccess,
        out bool forum, out ulong discordId)
    {
        forum = path == "/nexus/v1/forum/events";
        discordId = 0;
        if (!headers.TryGetValue("Authorization", out var auth) || auth.Count != 1 ||
            auth[0] is not { Length: <= 240 } supplied ||
            !CryptographicOperations.FixedTimeEquals(digest, SHA256.HashData(Encoding.UTF8.GetBytes(supplied))))
            return HttpStatusCode.Unauthorized;

        if (forum)
        {
            if (forumAccess == null || !forumAccess.Accepts(headers))
                return HttpStatusCode.Forbidden;
            return method == HttpMethod.Get ? HttpStatusCode.OK : HttpStatusCode.MethodNotAllowed;
        }

        return headers.TryGetValue("X-Nexus-Discord-User", out var discord) && discord.Count == 1 &&
               ulong.TryParse(discord[0], NumberStyles.None, CultureInfo.InvariantCulture, out discordId) && discordId != 0
            ? HttpStatusCode.OK
            : HttpStatusCode.BadRequest;
    }

    private void RegisterNexus()
    {
        var secret = Environment.GetEnvironmentVariable("RUCM_NEXUS_API_TOKEN");
        if (secret is not { Length: >= 32 and <= 200 })
            return;

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + secret));
        ForumAccess = NexusForumAccess.Create(secret, Environment.GetEnvironmentVariable("RUCM_NEXUS_AHELP_FORUM_ID"),
            Environment.GetEnvironmentVariable("RUCM_NEXUS_AHELP_FORUM_KEY"));
        _statusHost.AddHandler(async context =>
        {
            if (!context.Url.AbsolutePath.StartsWith("/nexus/v1/", StringComparison.Ordinal))
                return false;

            context.ResponseHeaders["Cache-Control"] = "no-store";
            context.ResponseHeaders["X-Content-Type-Options"] = "nosniff";
            var authorization = AuthorizeNexusRequest(context.Url.AbsolutePath, context.RequestMethod,
                context.RequestHeaders, digest, ForumAccess, out var forum, out var discordId);
            if (authorization != HttpStatusCode.OK)
            {
                await context.RespondErrorAsync(authorization);
                return true;
            }

            if (!await _nexusRequests.WaitAsync(0))
            {
                await context.RespondErrorAsync(HttpStatusCode.TooManyRequests);
                return true;
            }

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                if (forum)
                {
                    await NexusForumEventsAsync(context, timeout.Token);
                    return true;
                }
                var actor = await _db.GetNexusIdentityByDiscord(discordId, timeout.Token);
                if (actor == null)
                    await context.RespondErrorAsync(HttpStatusCode.Forbidden);
                else
                    await HandleNexusAsync(context, actor, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                await context.RespondErrorAsync(HttpStatusCode.ServiceUnavailable);
            }
            catch (Exception ex)
            {
                _sawmill.Error($"Nexus request failed ({ex.GetType().Name})");
                await context.RespondErrorAsync(HttpStatusCode.InternalServerError);
            }
            finally
            {
                _nexusRequests.Release();
            }

            return true;
        });
    }

    private async Task HandleNexusAsync(IStatusHandlerContext context, NexusIdentity actor, CancellationToken cancel)
    {
        var path = context.Url.AbsolutePath;
        if (path is "/nexus/v1/cases/self" or "/nexus/v1/staff/cases" or "/nexus/v1/cases/action")
        {
            await NexusCasesAsync(context, actor, cancel);
            return;
        }
        if (path == "/nexus/v1/tickets/self/reply")
        {
            if (context.RequestMethod != HttpMethod.Post)
                await context.RespondErrorAsync(HttpStatusCode.MethodNotAllowed);
            else
                await NexusPlayerReplyAsync(context, actor, cancel);
            return;
        }
        if (path == "/nexus/v1/staff/moderation")
        {
            await NexusModerateAsync(context, actor, cancel);
            return;
        }

        if (path == "/nexus/v1/tickets/action")
        {
            if (context.RequestMethod != HttpMethod.Post)
            {
                await context.RespondErrorAsync(HttpStatusCode.MethodNotAllowed);
                return;
            }

            if (await ReadNexusAction(context, cancel) is not {} request)
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            if (!NexusActorMatches(actor, request.ExpectedActor))
            {
                await context.RespondErrorAsync(HttpStatusCode.Conflict);
                return;
            }

            var admin = await NexusStaffAsync(actor, AdminFlags.Adminhelp, cancel);
            if (admin == null)
            {
                await context.RespondErrorAsync(HttpStatusCode.Forbidden);
                return;
            }

            var task = await RunOnMainThread<Task<NexusTicketResult>>(() => StartNexusTicketAction(actor, admin, request));
            var result = await task;
            await context.RespondJsonAsync(new { result.Message }, result.Status);
            return;
        }

        if (context.RequestMethod != HttpMethod.Get)
        {
            await context.RespondErrorAsync(HttpStatusCode.MethodNotAllowed);
            return;
        }

        var query = System.Web.HttpUtility.ParseQueryString(context.Url.Query);
        var page = int.TryParse(query["page"], out var parsed) ? Math.Clamp(parsed, 0, 199) : 0;
        var offset = page * NexusPageSize;
        var user = new NetUserId(actor.PlayerId);
        switch (path)
        {
            case "/nexus/v1/session":
                await context.RespondJsonAsync(await NexusSessionAsync(user, cancel));
                return;
            case "/nexus/v1/server/live":
            case "/nexus/v1/server/jobs":
            case "/nexus/v1/server/maps":
                await NexusLiveAsync(context, user, path, offset, query["job"], query["q"], cancel);
                return;
            case "/nexus/v1/profile/activity":
                await NexusActivityAsync(context, actor.PlayerId, query["days"], cancel);
                return;
            case "/nexus/v1/profile/career":
                await NexusCareerAsync(context, actor.PlayerId, cancel);
                return;
            case "/nexus/v1/profile/character":
                await NexusCharacterAsync(context, user, query["slot"], query["id"], cancel);
                return;
            case "/nexus/v1/project":
                await NexusProjectAsync(context, query, page, cancel);
                return;
            case "/nexus/v1/profile/self":
                var profile = await _db.GetPlayerRecordByUserId(user, cancel);
                var playtimes = await _db.GetPlayTimes(actor.PlayerId, cancel);
                var timers = await NexusTrackerPageAsync(playtimes, offset, staff: false);
                var preferences = await _db.GetPlayerPreferencesAsync(user, cancel);
                await context.RespondJsonAsync(new
                {
                    account = profile?.LastSeenUserName,
                    linked = true,
                    overallSeconds = NexusOverallSeconds(playtimes),
                    trackers = timers.Entries,
                    totalTrackers = timers.Total,
                    characters = preferences?.Profiles.OrderBy(entry => entry.Slot)
                        .Select(entry => new { entry.Id, entry.Slot, name = entry.CharacterName, entry.Species,
                            selected = entry.Slot == preferences.SelectedCharacterSlot }),
                });
                return;
            case "/nexus/v1/rounds/self":
                await context.RespondJsonAsync(new { rounds = await _db.GetNexusRoundHistory(actor.PlayerId, offset, NexusPageSize, cancel) });
                return;
            case "/nexus/v1/staff/logs":
                await NexusLogsAsync(context, actor, query, cancel);
                return;
            case "/nexus/v1/staff/ticket-metrics":
                var metricsAllowed = await NexusStaffAsync(actor, AdminFlags.Adminhelp | AdminFlags.Admin, cancel) != null;
                if (!metricsAllowed)
                    break;
                if (query["fromRound"] is not {} first)
                {
                    var metrics = await RunOnMainThread(CurrentNexusTicketMetrics);
                    AuditNexus(actor, "tickets.metrics", "current-round");
                    await context.RespondJsonAsync(metrics);
                    return;
                }

                if (!int.TryParse(first, out var firstRound) || !int.TryParse(query["toRound"] ?? first, out var lastRound) ||
                    firstRound <= 0 || lastRound < firstRound || lastRound == int.MaxValue || lastRound - firstRound > 13)
                {
                    await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                    return;
                }

                var metricsJournal = await RunOnMainThread(() => _entityManager.System<Content.Server._RuMC14.Nexus.NexusTicketJournal>());
                var totals = await metricsJournal.MeasureAsync(firstRound, lastRound, cancel);
                AuditNexus(actor, "tickets.metrics", $"{firstRound}-{lastRound}");
                await context.RespondJsonAsync(totals);
                return;
            case "/nexus/v1/staff/penalties":
                if (await NexusStaffAsync(actor, AdminFlags.Ban, cancel) is not {} penaltyStaff)
                    break;
                if (await ResolveNexusAccountAsync(context, query["player"], cancel) is not {} penalized)
                    return;

                AuditNexus(actor, "penalties.read", penalized.UserId.ToString());
                await SendNexusPenalties(context, penalized.UserId, offset, penalized.LastSeenUserName,
                    await NexusModerationMenuAsync(penaltyStaff, penalized.UserId, cancel));
                return;
            case "/nexus/v1/penalties/self":
                await SendNexusPenalties(context, user, offset);
                return;
            case "/nexus/v1/profile/roles":
            case "/nexus/v1/staff/roles":
                var forStaff = path == "/nexus/v1/staff/roles";
                if (forStaff && await NexusStaffAsync(actor, AdminFlags.Ban, cancel) == null)
                    break;
                var search = query["q"]?.Trim();
                if (search is { Length: > 100 } || search?.Any(char.IsControl) == true)
                {
                    await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                    return;
                }

                await context.RespondJsonAsync(await NexusRolePageAsync(actor.PlayerId, offset, forStaff, search,
                    !forStaff && query["whitelist"] == "true", cancel));
                return;
            case "/nexus/v1/profile/progress":
                await NexusProgressAsync(context, actor, query["role"], cancel);
                return;
            case "/nexus/v1/profile/public":
                await NexusPublicProfileAsync(context, query["name"], cancel);
                return;
            case "/nexus/v1/staff/profile":
                if (await NexusStaffAsync(actor, AdminFlags.ViewNotes, cancel) == null)
                    break;
                if (await ResolveNexusPlayerAsync(context, query["player"], cancel) is not {} staffTarget)
                    return;

                await NexusStaffProfileAsync(context, actor, staffTarget, offset, cancel);
                return;
            case "/nexus/v1/staff/find":
                if (await NexusStaffAsync(actor, AdminFlags.ViewNotes, cancel) == null)
                    break;
                await SendNexusPlayerAsync(context, actor, query["q"], offset, cancel);
                return;
            case "/nexus/v1/staff/notes":
                if (await NexusStaffAsync(actor, AdminFlags.ViewNotes, cancel) is not {} noteStaff)
                    break;
                if (await ResolveNexusAccountAsync(context, query["player"], cancel) is not {} target)
                    return;

                var notes = await _db.GetAllAdminRemarks(target.UserId.UserId);
                AuditNexus(actor, "notes", target.UserId.ToString());
                await context.RespondJsonAsync(new
                {
                    player = target.UserId.UserId,
                    account = target.LastSeenUserName,
                    canModerate = await NexusModerationMenuAsync(noteStaff, target.UserId, cancel),
                    total = notes.Count,
                    notes = notes.OrderByDescending(note => note.CreatedAt).Skip(offset).Take(NexusPageSize).Select(note => new
                    {
                        note.Id, note.Message, note.CreatedAt, note.LastEditedAt, note.ExpirationTime, note.Deleted,
                        severity = note switch
                        {
                            AdminNoteRecord detail => detail.Severity.ToString(),
                            BanNoteRecord ban => ban.Severity.ToString(),
                            _ => null,
                        },
                        secret = note is AdminNoteRecord record ? record.Secret : (bool?) null,
                        kind = note switch
                        {
                            AdminNoteRecord => "Note",
                            AdminWatchlistRecord => "Watchlist",
                            AdminMessageRecord => "Message",
                            BanNoteRecord => "Ban",
                            _ => "Other",
                        },
                        author = note.CreatedBy?.LastSeenUserName,
                        editor = note.LastEditedBy?.LastSeenUserName,
                        rounds = note.Rounds.Select(round => round.Id),
                    }),
                });
                return;
            case "/nexus/v1/tickets/self":
                await context.RespondJsonAsync(await NexusPersonalTicketAsync(user, offset, cancel));
                return;
            case "/nexus/v1/tickets":
            case "/nexus/v1/tickets/duty":
                if (await NexusStaffAsync(actor, AdminFlags.Adminhelp, cancel) is not {} queueStaff)
                    break;
                var duty = path == "/nexus/v1/tickets/duty";
                var filter = query["filter"];
                var listing = await RunOnMainThread(() => NexusTicketQueue(queueStaff, duty, filter, page));
                if (listing == null)
                {
                    await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                    return;
                }

                AuditNexus(actor, duty ? "tickets.duty" : "tickets", "list");
                await context.RespondJsonAsync(listing);
                return;
            case "/nexus/v1/tickets/archive":
                if (await NexusStaffAsync(actor, AdminFlags.Adminhelp, cancel) == null)
                    break;
                if (!int.TryParse(query["round"], out var archiveRound) || archiveRound <= 0 ||
                    !int.TryParse(query["ticket"], out var archiveTicket) || archiveTicket <= 0)
                {
                    await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                    return;
                }

                if (await ResolveNexusPlayerAsync(context, query["player"], cancel) is not {} archivePlayer)
                    return;

                var journal = await RunOnMainThread(() => _entityManager.System<Content.Server._RuMC14.Nexus.NexusTicketJournal>());
                var archived = await journal.ReadAsync(archiveRound, archivePlayer, archiveTicket, offset, NexusPageSize, cancel);
                AuditNexus(actor, "tickets.archive", $"{archiveRound}/{archiveTicket}/{archivePlayer:D}");
                if (archived == null)
                    await context.RespondErrorAsync(HttpStatusCode.NotFound);
                else
                    await context.RespondJsonAsync(new { round = archiveRound, ticket = archiveTicket, entries = archived });
                return;
            case "/nexus/v1/tickets/history":
                if (await NexusStaffAsync(actor, AdminFlags.Adminhelp, cancel) is not {} staff)
                    break;

                int? ticketNumber = null;
                if (query["ticket"] is {} number)
                {
                    if (!int.TryParse(number, out var parsedTicket) || parsedTicket <= 0)
                    {
                        await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                        return;
                    }

                    ticketNumber = parsedTicket;
                }

                Guid? ticketPlayer = null;
                if (query["player"] != null || ticketNumber == null)
                {
                    ticketPlayer = await ResolveNexusPlayerAsync(context, query["player"], cancel);
                    if (ticketPlayer == null)
                        return;
                }

                var detail = await RunOnMainThread<object?>(() =>
                {
                    var tickets = _entityManager.System<CMUTicketSystem>();
                    var selected = ticketNumber is {} id
                        ? tickets.FindTicket(id)
                        : tickets.GetTicket(new NetUserId(ticketPlayer!.Value));
                    if (ticketNumber != null && (selected == null ||
                        ticketPlayer is {} expectedPlayer && selected.Player.UserId != expectedPlayer))
                        return null;

                    var channel = selected?.Player ?? new NetUserId(ticketPlayer!.Value);
                    var lines = tickets.GetHistory(channel);
                    return new
                    {
                        instance = _nexusInstance, round = _entityManager.System<GameTicker>().RoundId,
                        actorKey = NexusDutyKey(user), counts = tickets.GetNexusTicketCounts(user),
                        ticket = selected != null ? NexusTicketSummary(selected, staff, tickets) : null,
                        total = lines.Count,
                        history = lines.Reverse().Skip(offset).Take(NexusPageSize)
                            .Select(line => NexusStaffLine(selected, line)).ToArray(),
                    };
                });
                if (detail == null)
                {
                    await context.RespondErrorAsync(HttpStatusCode.NotFound);
                    return;
                }

                AuditNexus(actor, "tickets.history", ticketNumber is {} ticketId ? $"ticket={ticketId}" : ticketPlayer.ToString()!);
                await context.RespondJsonAsync(detail);
                return;

            default:
                await context.RespondErrorAsync(HttpStatusCode.NotFound);
                return;
        }

        AuditNexus(actor, "denied", path);
        await context.RespondErrorAsync(HttpStatusCode.Forbidden);
    }

    private async Task SendNexusPlayerAsync(IStatusHandlerContext context, NexusIdentity actor, string? term, int offset, CancellationToken cancel)
    {
        term = term?.Trim();
        if (string.IsNullOrEmpty(term) || term.Length > 80 || term.Any(char.IsControl))
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        if (term.StartsWith("char:", StringComparison.OrdinalIgnoreCase) ||
            term.StartsWith("round:", StringComparison.OrdinalIgnoreCase))
        {
            var isCharacter = term.StartsWith("char:", StringComparison.OrdinalIgnoreCase);
            var value = term[(isCharacter ? 5 : 6)..].Trim();
            var round = 0;
            if (value.Length == 0 || (!isCharacter && (!int.TryParse(value, out round) || round <= 0)))
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            var players = await _db.FindNexusPlayers(isCharacter ? value : null, isCharacter ? null : round, offset, cancel);
            AuditNexus(actor, isCharacter ? "find.character" : "find.round", $"count={players.Count}");
            await context.RespondJsonAsync(new { players });
            return;
        }

        var record = await FindNexusPlayerAsync(term, cancel);

        if (record == null)
        {
            AuditNexus(actor, "find", "no-match");
            await context.RespondJsonAsync(new { players = Array.Empty<object>() });
            return;
        }

        var identity = await _db.GetNexusIdentityByPlayer(record.UserId.UserId, cancel);
        AuditNexus(actor, "find", record.UserId.ToString());
        await context.RespondJsonAsync(new
        {
            players = new[]
            {
                new { id = record.UserId.UserId, account = record.LastSeenUserName,
                    discord = identity?.DiscordId.ToString(CultureInfo.InvariantCulture), lastSeen = record.LastSeenTime },
            },
        });
    }

    private async Task<Guid?> ResolveNexusPlayerAsync(IStatusHandlerContext context, string? value, CancellationToken cancel)
    {
        if (value is { Length: <= 80 } && !value.Any(char.IsControl) && Guid.TryParse(value, out var id) && id != Guid.Empty)
            return id;

        return (await ResolveNexusAccountAsync(context, value, cancel))?.UserId.UserId;
    }

    private async Task<PlayerRecord?> ResolveNexusAccountAsync(IStatusHandlerContext context, string? value, CancellationToken cancel)
    {
        var term = value?.Trim();
        if (term is not { Length: > 0 and <= 80 } || term.Any(char.IsControl))
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return null;
        }

        var record = await FindNexusPlayerAsync(term, cancel);
        if (record == null)
            await context.RespondErrorAsync(HttpStatusCode.NotFound);

        return record;
    }


    internal async Task<PlayerRecord?> FindNexusPlayerAsync(string term, CancellationToken cancel)
    {
        var discord = term.StartsWith("<@", StringComparison.Ordinal) && term.EndsWith('>')
            ? term[2..^1].TrimStart('!') : term;
        PlayerRecord? record;
        if (Guid.TryParse(term, out var userId))
            record = await _db.GetPlayerRecordByUserId(new NetUserId(userId), cancel);
        else if (ulong.TryParse(discord, NumberStyles.None, CultureInfo.InvariantCulture, out var snowflake))
            record = await _db.GetNexusIdentityByDiscord(snowflake, cancel) is {} link
                ? await _db.GetPlayerRecordByUserId(new NetUserId(link.PlayerId), cancel) : null;
        else
            record = await _db.GetPlayerRecordByUserName(term, cancel);
        return record;
    }

    private async Task SendNexusPenalties(IStatusHandlerContext context, NetUserId user, int offset,
        string? account = null, NexusModerationMenu? canModerate = null)
    {
        var server = await _db.GetBansAsync(null, user, null, null);
        var roles = await _db.GetBansAsync(null, user, null, null, type: BanType.Role);
        var now = DateTimeOffset.UtcNow;
        await context.RespondJsonAsync(new
        {
            account, player = account == null ? (Guid?) null : user.UserId, canModerate,
            total = server.Count + roles.Count,
            appeal = _config.GetCVar(CCVars.InfoLinksAppeal),
            penalties = server.Concat(roles).OrderByDescending(ban => ban.BanTime).Skip(offset).Take(NexusPageSize)
                .Select(ban => new
                {
                    ban.Id, kind = ban.Type.ToString(), ban.Reason, ban.BanTime, ban.ExpirationTime,
                    canModify = canModerate?.Bans == true && NexusSingleBan(ban, user, now),
                    version = canModerate != null ? NexusBanVersion(ban) : null,
                    active = BanManager.NexusBanActive(ban, now),
                    revoked = ban.Unban != null, ban.RoundIds, roles = ban.Roles?.Select(role => role.RoleId),
                }),
        });
    }

    internal object NexusPersonalTicket(NetUserId user, int offset, string? writeBlockedReason = null)
    {
        var tickets = _entityManager.System<CMUTicketSystem>();
        var ticket = tickets.GetTicket(user);
        if (_config.GetCVar(CCVars.AhelpRateLimitCount) <= 0)
            writeBlockedReason ??= "unavailable";
        var visible = tickets.GetHistory(user).Where(line => !line.AdminOnly &&
            (line.PlayerVisibleText != null || NexusTicketJournal.IsAcknowledgement(user, line))).ToArray();
        var acknowledgement = _loc.GetString("cmu-ahelp-ticket-acknowledge-text");
        return new
        {
            instance = _nexusInstance, round = _entityManager.System<GameTicker>().RoundId,
            actorKey = NexusDutyKey(user), canWrite = writeBlockedReason == null, writeBlockedReason,
            ticket = ticket == null ? null : new
            {
                ticket.Id, status = ticket.Status.ToString(), ticket.OpenedAt, ticket.ClosedAt, ticket.CloseReason,
                acknowledged = ticket.AcknowledgedBy != null,
                version = tickets.NexusActivity(ticket).Version,
                waiting = ticket.Status != CMUTicketStatus.Closed && tickets.NexusActivity(ticket).WaitingSince != null,
            },
            total = visible.Length,
            history = visible.Reverse().Skip(offset).Take(NexusPageSize)
                .Select(line => new
                {
                    line.SentAt, text = line.PlayerVisibleText ?? acknowledgement, fromMe = line.TrueSender == user,
                    acknowledged = line.PlayerVisibleText == null,
                }),
        };
    }

    internal object? NexusTicketQueue(NexusStaffAccess staff, bool duty, string? filter, int page)
    {
        var tickets = _entityManager.System<CMUTicketSystem>();
        var limit = duty ? 100 : NexusPageSize;
        if (tickets.GetNexusTicketPage(staff.UserId, duty ? "active" : filter, page * limit, limit) is not {} result)
            return null;

        var round = _entityManager.System<GameTicker>().RoundId;
        var counts = tickets.GetNexusTicketCounts(staff.UserId);
        if (duty)
        {
            return new
            {
                instance = _nexusInstance, round, counts, total = result.Total,
                tickets = result.Tickets.Select(ticket =>
                {
                    var state = tickets.NexusActivity(ticket);
                    return new
                    {
                        // CMU14: distinguish a carried lobby ticket from reuse of its number.
                        id = ticket.Id, openedAt = ticket.OpenedAt, claimed = ticket.ClaimedBy != null,
                        claimedByMe = ticket.ClaimedBy == staff.UserId,
                        owner = ticket.ClaimedBy is {} owner ? NexusDutyKey(owner) : null,
                        waiting = state.WaitingSince != null, waitingSince = state.WaitingSince,
                        lastPlayerAt = state.LastPlayerAt, version = state.Version,
                    };
                }).ToArray(),
            };
        }

        return new
        {
            instance = _nexusInstance, round, counts, filter, total = result.Total,
            tickets = result.Tickets.Select(ticket => NexusTicketSummary(ticket, staff, tickets)).ToArray(),
        };
    }

    internal object NexusTicketSummary(CMUTicketInfo ticket, NexusStaffAccess staff, CMUTicketSystem tickets)
    {
        var state = tickets.NexusActivity(ticket);
        var mine = ticket.Status == CMUTicketStatus.Claimed && ticket.ClaimedBy == staff.UserId;
        var waitingSince = ticket.Status == CMUTicketStatus.Closed ? null : state.WaitingSince;
        var followUp = waitingSince != null && state.FirstReplyAt < waitingSince &&
                       state.LastPlayerAt >= waitingSince && state.LastPlayerAt > ticket.OpenedAt.ToUniversalTime();
        var (preview, latestPlayerPreview) = NexusTicketPreviews(ticket, tickets.GetHistory(ticket.Player),
            followUp ? state.LastPlayerAt : null);
        return new
        {
            ticket.Id, player = ticket.Player.UserId, ticket.PlayerName, status = ticket.Status.ToString(),
            preview, latestPlayerPreview,
            claimedByMe = mine, answered = ticket.AnsweredBy != null, acknowledged = ticket.AcknowledgedBy != null,
            canAcknowledge = ticket.Status == CMUTicketStatus.Open && ticket.AcknowledgedBy == null && ticket.AnsweredBy == null,
            canAssign = ticket.Status != CMUTicketStatus.Closed && (mine || staff.Data.HasFlag(AdminFlags.Admin)),
            waiting = waitingSince != null, waitingSince, lastActivity = state.LastActivity,
            lastPlayerAt = state.LastPlayerAt, version = state.Version,
            online = _playerManager.TryGetSessionById(ticket.Player, out _),
            ticket.ClaimedByName, ticket.OpenedAt, ticket.ClosedAt, ticket.ClosedByName, ticket.CloseReason,
        };
    }

    internal static object NexusStaffLine(CMUTicketInfo? ticket, CMUTicketMessageEntry line)
    {
        var system = line.TrueSender == SharedBwoinkSystem.SystemUserId;
        var player = line.TrueSender == ticket?.Player;
        var ack = ticket != null && NexusTicketJournal.IsAcknowledgement(ticket.Player, line);
        var plain = FormattedMessage.RemoveMarkupPermissive(line.Text).Trim();
        var split = system ? -1 : plain.IndexOf(": ", StringComparison.Ordinal);
        var name = player ? ticket?.PlayerName : split <= 0 ? null : plain[..split].Trim();
        if (name != null && !player)
            name = name[(name.LastIndexOf(' ') + 1)..];
        return new
        {
            line.SentAt, author = line.TrueSender.UserId, line.Text, line.AdminOnly,
            authorName = name, body = line.PlayerVisibleText ?? (split < 0 ? plain : plain[(split + 2)..]),
            kind = system ? "system" : player ? "player" : ack ? "acknowledge" : "staff",
        };
    }

    private static (string? Opening, string? Latest) NexusTicketPreviews(CMUTicketInfo ticket,
        IReadOnlyList<CMUTicketMessageEntry> history, DateTime? followUp)
    {
        // A channel can span several tickets. Match each public line exactly and reject ambiguous timestamps.
        string? opening = null, latest = null;
        var openingMatches = 0;
        var latestMatches = 0;
        foreach (var line in history)
        {
            if (line.AdminOnly || line.TrueSender != ticket.Player)
                continue;

            if (line.SentAt == ticket.OpenedAt)
            {
                openingMatches++;
                opening = line.PlayerVisibleText;
            }
            if (followUp != null && line.SentAt.ToUniversalTime() == followUp)
            {
                latestMatches++;
                latest = line.PlayerVisibleText;
            }
        }

        return (openingMatches == 1 ? NexusPreviewText(opening) : null,
            latestMatches == 1 ? NexusPreviewText(latest) : null);
    }

    private static string? NexusPreviewText(string? text)
    {
        const int limit = 120;
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (text.Length <= limit)
            return text;

        return text[..(char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit)];
    }

    private void AuditNexus(NexusIdentity actor, string operation, string target)
    {
        _sawmill.Info($"Nexus {operation} actor={actor.PlayerId:D} discord={actor.DiscordId} target={target}");
    }

    private static async Task<NexusTicketRequest?> ReadNexusAction(IStatusHandlerContext context, CancellationToken cancel)
    {
        var buffer = new byte[16_385];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await context.RequestBody.ReadAsync(buffer.AsMemory(length), cancel);
            if (read == 0)
                break;
            length += read;
        }

        if (length == buffer.Length)
            return null;
        try
        {
            return JsonSerializer.Deserialize<NexusTicketRequest>(buffer.AsSpan(0, length), NexusInput);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal Task<NexusTicketResult> StartNexusTicketAction(NexusIdentity actor, NexusStaffAccess admin, NexusTicketRequest request)
    {
        var round = _entityManager.System<GameTicker>().RoundId;
        if (request.Instance != _nexusInstance || request.Round != round || !NexusActorMatches(actor, request.ExpectedActor))
            return Task.FromResult(new NexusTicketResult(HttpStatusCode.Conflict, "ticket snapshot expired"));
        if (request.OperationId == Guid.Empty || request.Player == Guid.Empty || request.Id <= 0)
            return Task.FromResult(new NexusTicketResult(HttpStatusCode.BadRequest, "missing ticket or operation id"));

        if (_nexusTicketRound != round)
        {
            _nexusTicketRound = round;
            _nexusTicketRequests.Clear();
        }

        if (_nexusTicketRequests.TryGetValue(request.OperationId, out var previous))
            return previous.Actor == actor.PlayerId && previous.Request == request ? previous.Result :
                Task.FromResult(new NexusTicketResult(HttpStatusCode.Conflict, "operation id reused"));
        if (_nexusTicketRequests.Count >= 4096)
            return Task.FromResult(new NexusTicketResult(HttpStatusCode.TooManyRequests, "round operation limit reached"));

        var task = ApplyNexusTicketAction(actor, admin, request);
        _nexusTicketRequests.Add(request.OperationId, (actor.PlayerId, request, task));
        return task;
    }

    private async Task<NexusTicketResult> ApplyNexusTicketAction(NexusIdentity actor, NexusStaffAccess admin, NexusTicketRequest request)
    {
        var player = new NetUserId(request.Player);
        var tickets = _entityManager.System<CMUTicketSystem>();
        CMUTicketInfo? Current()
        {
            var selected = tickets.GetTicket(player);
            return selected != null && selected.Id == request.Id &&
                   (selected.Status == CMUTicketStatus.Closed) == (request.Action == "reopen") &&
                   tickets.NexusVersionMatches(selected, request.ExpectedVersion) &&
                   request.Round == _entityManager.System<GameTicker>().RoundId ? selected : null;
        }

        if (Current() is not {} ticket)
            return new NexusTicketResult(HttpStatusCode.Conflict, "ticket state changed");

        NexusStaffAccess? assignee = null;
        if (request.Action == "assign" && request.Text?.Trim() is { Length: > 0 and <= 80 } assigneeText)
        {
            if (await FindNexusPlayerAsync(assigneeText, default) is {} next)
                assignee = await ResolveNexusStaffAsync(next.UserId, AdminFlags.Adminhelp, default);
            if (await NexusStaffAsync(actor, AdminFlags.Adminhelp) is not {} current)
                return new NexusTicketResult(HttpStatusCode.Forbidden, "permission required");
            admin = current;
            if (Current() is not {} latest)
                return new NexusTicketResult(HttpStatusCode.Conflict, "ticket state changed");
            ticket = latest;
            if (assignee?.UserId == admin.UserId && ticket.ClaimedBy is {} owner && owner != admin.UserId)
                return new NexusTicketResult(HttpStatusCode.Conflict, "ticket state changed");
        }

        if (request.Action is not ("acknowledge" or "claim" or "release" or "close" or "reply" or "comment" or "reopen" or "assign"))
            return new NexusTicketResult(HttpStatusCode.BadRequest, "unsupported ticket action");

        var body = request.Text?.Trim() ?? "";
        if (body.Length > 1000 || body.Any(char.IsControl))
            return new NexusTicketResult(HttpStatusCode.BadRequest, "invalid text");

        var result = request.Action switch
        {
            "acknowledge" => tickets.TryAcknowledge(player, admin.UserId, admin.Name),
            "claim" when ticket.ClaimedBy == null || ticket.ClaimedBy == admin.UserId =>
                tickets.TryClaim(player, admin.UserId, admin.Name),
            "reopen" when request.Confirmed && body.Length > 0 =>
                tickets.NexusReopen(player, admin.UserId, admin.Name, body),
            "assign" when assignee != null && (ticket.ClaimedBy == admin.UserId || admin.Data.HasFlag(AdminFlags.Admin)) =>
                tickets.NexusAssign(player, admin.UserId, admin.Name, assignee.UserId, assignee.Name),
            "release" when ticket.ClaimedBy == admin.UserId => tickets.TryUnclaim(player, admin.UserId, admin.Name),
            "close" when ticket.ClaimedBy == admin.UserId && request.Confirmed && body.Length > 0 =>
                tickets.TryClose(player, admin.UserId, admin.Name, body),
            "reply" or "comment" when body.Length > 0 => await _entityManager.System<BwoinkSystem>()
                .TrySendNexusReply(admin.UserId, admin.Name, admin.Data, admin.Session, player, request.Round, request.Id,
                    body, request.Action == "comment", async () => await NexusStaffAsync(actor, AdminFlags.Adminhelp) != null,
                    request.ExpectedVersion)
                ? CMUTicketActionResult.Success : CMUTicketActionResult.NoTicket,
            _ => CMUTicketActionResult.NotClaimed,
        };

        AuditNexus(actor, $"ticket.{request.Action}", $"{request.Round}/{request.Id}/{request.OperationId:D} {result}");
        if (result == CMUTicketActionResult.NoTicket && Current() == null)
            return new NexusTicketResult(HttpStatusCode.Conflict, "ticket state changed");
        return new NexusTicketResult(result == CMUTicketActionResult.Success ? HttpStatusCode.OK : HttpStatusCode.Conflict, result.ToString());
    }

    internal sealed record NexusTicketRequest(Guid Instance, int Round, int Id, Guid Player, Guid OperationId,
        string Action, string? Text, bool Confirmed, string? ExpectedVersion = null, string? ExpectedActor = null);
    internal sealed record NexusTicketResult(HttpStatusCode Status, string Message);
}

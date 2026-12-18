using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration.Logs;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Database;
using Robust.Server.ServerStatus;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    private async Task NexusLogsAsync(IStatusHandlerContext context, NexusIdentity actor, NameValueCollection query,
        CancellationToken cancel)
    {
        if (await NexusStaffAsync(actor, AdminFlags.Logs | AdminFlags.Pii, cancel) == null)
        {
            AuditNexus(actor, "logs.denied", "scope");
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }

        var format = query["format"] ?? "json";
        var search = query["text"]?.Trim();
        if (!int.TryParse(query["round"] ?? "0", out var round) || round < 0 ||
            (format is not ("txt" or "csv" or "json")) || search is { Length: > 80 })
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        if (round == 0)
            round = await RunOnMainThread(() => _entityManager.System<Content.Server.GameTicking.GameTicker>().RoundId);
        if (round <= 0)
        {
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
            return;
        }

        var filter = new LogFilter { Round = round, Limit = 100, Search = search, OrderByLogId = true, CancellationToken = cancel };
        if (query["player"] is {} player)
        {
            if (!Guid.TryParse(player, out var id))
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            filter.AnyPlayers = [id];
        }

        if (query["type"] is {} logType)
        {
            if (!Enum.TryParse<LogType>(logType, true, out var type) || !Enum.IsDefined(type))
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            filter.Types = [type];
        }

        if (query["impact"] is {} logImpact)
        {
            if (!Enum.TryParse<LogImpact>(logImpact, true, out var impact) || !Enum.IsDefined(impact))
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            filter.Impacts = [impact];
        }

        if (query["before"] is {} cursor)
        {
            if (!int.TryParse(cursor, out var log) || log <= 0)
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            filter.LastLogId = log;
        }

        if (!NexusLogDate(query["from"], out var since) || !NexusLogDate(query["until"], out var until))
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        filter.After = since;
        filter.Before = until;

        var records = new List<SharedAdminLog>(100);
        await foreach (var log in _db.GetAdminLogs(filter).WithCancellation(cancel))
            records.Add(log);

        AuditNexus(actor, $"logs.{format}", $"{round} records={records.Count}");
        var next = records.Count == 100 ? records[^1].Id : (int?) null;
        if (next != null)
            context.ResponseHeaders["X-Nexus-Next"] = next.Value.ToString(CultureInfo.InvariantCulture);
        switch (format)
        {
            case "txt":
                await context.RespondAsync(string.Join("\n", records.Select(item =>
                    $"{item.Date:O}\t{item.Type}\t{item.Message}")), HttpStatusCode.OK);
                break;
            case "csv":
                await context.RespondAsync("id,time,type,impact,message\r\n" + string.Join("\r\n", records.Select(item =>
                    $"{item.Id},{item.Date:O},{item.Type},{item.Impact},{EscapeNexusCsv(item.Message)}")),
                    HttpStatusCode.OK, "text/csv; charset=utf-8");
                break;
            default:
                await context.RespondJsonAsync(new
                {
                    round, next,
                    records = records.Select(item => new
                    {
                        item.Id, item.Type, typeName = item.Type.ToString(), item.Impact, item.Date, item.Message, item.Players,
                    }),
                });
                break;
        }
    }

    private static bool NexusLogDate(string? value, out DateTime? result)
    {
        result = null;
        if (value == null)
            return true;
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            return false;

        result = date.UtcDateTime;
        return true;
    }

    private static string EscapeNexusCsv(string value)
    {
        var trimmed = value.TrimStart();
        if (trimmed.Length > 0 && ("=+-@".Contains(trimmed[0]) || value.StartsWith('\t') || value.StartsWith('\r')))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private object CurrentNexusTicketMetrics()
    {
        var tickets = _entityManager.System<CMUTicketSystem>();
        var replies = new List<double>();
        var closed = new List<double>();
        var waiting = 0;
        foreach (var ticket in tickets.NexusTickets)
        {
            var activity = tickets.NexusActivity(ticket);
            if (ticket.ClosedAt is {} ended)
                closed.Add(Math.Max(0, (ended.ToUniversalTime() - activity.OpenedAt.ToUniversalTime()).TotalSeconds));
            else if (activity.WaitingSince != null)
                waiting++;
            if (activity.FirstReplyAt is {} replied)
                replies.Add(Math.Max(0, (replied - activity.OpenedAt.ToUniversalTime()).TotalSeconds));
        }

        replies.Sort();
        return new
        {
            round = _entityManager.System<Content.Server.GameTicking.GameTicker>().RoundId,
            opened = tickets.TicketCount,
            answered = tickets.NexusTickets.Count(ticket => ticket.AnsweredBy != null),
            closed = closed.Count,
            open = tickets.TicketCount - closed.Count,
            waiting,
            replySample = replies.Count,
            meanFirstResponseSeconds = replies.Count == 0 ? (double?) null : replies.Average(),
            medianFirstResponseSeconds = replies.Count == 0 ? (double?) null :
                (replies[(replies.Count - 1) / 2] + replies[replies.Count / 2]) / 2,
            p95FirstResponseSeconds = replies.Count == 0 ? (double?) null : replies[(int) Math.Ceiling(replies.Count * 0.95) - 1],
            meanCloseSeconds = closed.Count == 0 ? (double?) null : closed.Average(),
        };
    }
}

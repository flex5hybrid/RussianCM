using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server._RuMC14.Nexus;

public sealed partial class NexusTicketJournal
{
    public async Task<object> MeasureAsync(int firstRound, int lastRound, CancellationToken cancel)
    {
        var roundStats = new List<object>();
        var missing = new List<int>();
        var processedBytes = 0L;
        for (var round = firstRound; round <= lastRound; round++)
        {
            if (!TryGetArchivePath(round, out var path))
            {
                missing.Add(round);
                continue;
            }

            processedBytes += new System.IO.FileInfo(path).Length;
            if (processedBytes > 64 * 1024 * 1024)
                return new { rounds = roundStats, unavailable = missing, nextRound = (int?) round };

            var stats = new Dictionary<(int Ticket, Guid Player), TicketMeasurement>();
            await foreach (var line in ReadRoundAsync(path, round, cancel))
            {
                var key = (line.TicketId, line.Player);
                if (!stats.TryGetValue(key, out var ticket))
                    stats[key] = ticket = new TicketMeasurement(line.Timestamp);
                ticket.Add(line);
            }

            var replies = stats.Values.Where(ticket => ticket.Reply != null).Select(ticket => ticket.Reply!.Value)
                .Order().ToArray();
            var closeTimes = stats.Values.Where(ticket => ticket.Close != null).Select(ticket => ticket.Close!.Value)
                .ToArray();
            var ownership = stats.Values.Where(ticket => ticket.LastAssignee != null).GroupBy(ticket => ticket.LastAssignee)
                .Select(group => new { assignee = group.Key, tickets = group.Count() }).OrderByDescending(item => item.tickets)
                .ThenBy(item => item.assignee, StringComparer.Ordinal).ToArray();
            roundStats.Add(new
            {
                round, opened = stats.Count, answered = replies.Length, closed = closeTimes.Length,
                unanswered = stats.Count - replies.Length, unclosed = stats.Count - closeTimes.Length,
                reopened = stats.Values.Sum(ticket => ticket.Reopened),
                meanFirstResponse = replies.Length == 0 ? (double?) null : replies.Average(),
                medianFirstResponse = replies.Length == 0 ? (double?) null :
                    (replies[(replies.Length - 1) / 2] + replies[replies.Length / 2]) / 2,
                p95FirstResponse = replies.Length == 0 ? (double?) null : replies[(int) Math.Ceiling(replies.Length * 0.95) - 1],
                meanClose = closeTimes.Length == 0 ? (double?) null : closeTimes.Average(),
                ownership,
            });
        }

        return new { rounds = roundStats, unavailable = missing, nextRound = (int?) null };
    }

    private sealed class TicketMeasurement(DateTime began)
    {
        public double? Reply;
        public double? Close;
        public int Reopened;
        public string? LastAssignee;

        public void Add(NexusTicketJournalLine line)
        {
            var elapsed = Math.Max(0, (line.Timestamp - began).TotalSeconds);
            if (line.Status == "Closed")
                Close = elapsed;
            else if (line.Status is "Open" or "Claimed" && Close != null)
            {
                Reopened++;
                Close = null;
            }

            if (line.ClaimedBy != null)
                LastAssignee = line.ClaimedBy;

            if (!line.StaffOnly && !line.Acknowledgement && line.Author is {} author && author != Guid.Empty && author != line.Player)
                Reply ??= elapsed;
        }
    }
}

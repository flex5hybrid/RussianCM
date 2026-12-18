using System.Net;
using System.Text.Json;

namespace Content.DiscordBot;

internal sealed record NexusPreferences(bool Available = false, bool Enabled = false, string? Role = null,
    DateTimeOffset? DutyUntil = null, string? DutyNotice = null, NexusWatch? Watch = null, string? WatchKey = null);

internal sealed record NexusWatch(bool Round = false, string? Map = null, string? MapName = null,
    string? Job = null, string? JobName = null)
{
    internal bool Any => Round || Map != null || Job != null;
}

public sealed partial class NexusSubscriptions
{
    // Shifts are opt-in, bound to one game identity and never persisted.
    private readonly object _dutyLock = new();
    private readonly Dictionary<ulong, Shift> _shifts = new();
    private readonly Dictionary<ulong, DateTimeOffset> _unreachable = new();
    private const string NoDm = "Открой личные сообщения от участников сервера RuCM и включи дежурство снова.";
    private const string NoAccess = "Для дежурства нужны действующая привязка и право на ахелпы.";
    private static readonly JsonSerializerOptions DutyJson = new(JsonSerializerDefaults.Web);

    private sealed class Shift(DateTimeOffset until)
    {
        internal readonly DateTimeOffset Until = until;
        internal readonly CancellationTokenSource Stop = new();
        internal string? Key;
        internal DutyFeed? Baseline;
        internal DateTimeOffset NextAlert;
        internal DateTimeOffset CheckAt;
        internal string? Notice;
    }

    private sealed record DutyEntry(int Id, bool Claimed, string? Owner, bool Waiting, DateTimeOffset? LastPlayerAt,
        DateTimeOffset? OpenedAt);
    private sealed record DutyPage(Guid Instance, int Round, int Total, DutyEntry[] Tickets);
    private sealed record DutyFeed(Guid Instance, int Round, Dictionary<int, DutyEntry> Tickets);
    private sealed record DutySession(Guid Instance, string? DutyKey, DutyAccess? Access);
    private sealed record DutyAccess(bool Tickets);

    private void ExpireShifts()
    {
        var now = _clock.GetUtcNow();
        foreach (var (actor, shift) in _shifts.Where(pair => pair.Value.Until <= now).ToArray())
        {
            _shifts.Remove(actor);
            shift.Stop.Cancel();
        }

        foreach (var actor in _unreachable.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
            _unreachable.Remove(actor);
    }

    private void EndShift(ulong actor, Shift shift, bool blocked = false)
    {
        lock (_dutyLock)
        {
            if (_shifts.GetValueOrDefault(actor) != shift)
                return;

            _shifts.Remove(actor);
            shift.Stop.Cancel();
            if (blocked)
            {
                if (_unreachable.Count >= Capacity)
                    _unreachable.Remove(_unreachable.MinBy(pair => pair.Value).Key);
                _unreachable[actor] = _clock.GetUtcNow().AddMinutes(15);
            }
        }
    }

    private (DateTimeOffset? Until, string? Notice) DutyStatus(ulong actor)
    {
        lock (_dutyLock)
        {
            ExpireShifts();
            if (_shifts.TryGetValue(actor, out var shift) && shift.Baseline != null)
                return (shift.Until, shift.Notice);

            return (null, _unreachable.ContainsKey(actor) ? NoDm : null);
        }
    }

    internal async Task<string> ConfigureDutyAsync(ulong actor, bool enabled)
    {
        Shift shift;
        lock (_dutyLock)
        {
            ExpireShifts();
            _unreachable.Remove(actor);
            if (!enabled)
            {
                if (_shifts.Remove(actor, out var existing))
                    existing.Stop.Cancel();
                return "Дежурство завершено. Личные подписки сохранены.";
            }

            if (_shifts.TryGetValue(actor, out var current))
                return current.Baseline == null ? "Проверяю личные сообщения." :
                    $"Дежурство уже включено до <t:{current.Until.ToUnixTimeSeconds()}:t>.";
            if (_shifts.Count >= Capacity)
                return "Сейчас слишком много дежурных. Попробуй позже.";

            shift = new Shift(_clock.GetUtcNow().AddHours(2));
            _shifts.Add(actor, shift);
        }

        try
        {
            var feed = await ReadDutyAsync(actor);
            if (feed == null || await DutyKeyAsync(actor, feed.Instance) is not { Length: > 0 } key)
                return NoAccess;

            var greeting = $"**RuCM · Дежурство до <t:{shift.Until.ToUnixTimeSeconds()}:t>**\n" +
                "Сюда придут уведомления о новых ахелпах, сообщениях игроков и назначениях. " +
                $"Открой {PanelCommand} на сервере RuCM, чтобы ответить или завершить дежурство.";
            if (!await DeliverDutyAsync(actor, shift, greeting))
                return shift.Stop.IsCancellationRequested && DutyStatus(actor).Notice == null ? "Дежурство отменено." : NoDm;

            lock (_dutyLock)
            {
                if (_shifts.GetValueOrDefault(actor) != shift)
                    return "Дежурство отменено.";
                shift.Key = key;
                shift.Baseline = feed;
                shift.CheckAt = _clock.GetUtcNow().AddMinutes(5);
            }
            return $"Дежурство включено до <t:{shift.Until.ToUnixTimeSeconds()}:t>. Проверка личных сообщений прошла.";
        }
        catch (Exception ex) when (NotificationError(ex))
        {
            return "Не удалось включить дежурство. Проверь личные сообщения и доступность Nexus.";
        }
        finally
        {
            if (shift.Baseline == null)
                EndShift(actor, shift);
        }
    }

    // One shared, text-free queue snapshot per poll. Only a queue larger than 100 needs another page.
    private async Task<DutyFeed?> ReadDutyAsync(ulong actor)
    {
        DutyFeed? feed = null;
        var total = 0;
        for (var index = 0; index < 100; index++)
        {
            var response = await _get(actor, index == 0 ? "tickets/duty" : $"tickets/duty?page={index}");
            if (response.Status == HttpStatusCode.Forbidden)
                return null;
            if (response.Status != HttpStatusCode.OK)
                throw new HttpRequestException();

            var page = JsonSerializer.Deserialize<DutyPage>(response.Body, DutyJson) ?? throw new JsonException();
            if (feed == null)
            {
                feed = new DutyFeed(page.Instance, page.Round, new());
                total = page.Total;
            }

            // Do not mistake a moving page boundary for a stream of new requests.
            if (page.Instance == Guid.Empty || page.Instance != feed.Instance || page.Round != feed.Round ||
                page.Total != total || page.Tickets == null || page.Tickets.Length > 100)
                throw new JsonException();

            foreach (var ticket in page.Tickets)
                if (ticket.Id <= 0 || ticket.Claimed != !string.IsNullOrEmpty(ticket.Owner) ||
                    !feed.Tickets.TryAdd(ticket.Id, ticket))
                    throw new JsonException();
            if (feed.Tickets.Count == total)
                return feed;
            if (feed.Tickets.Count > total || page.Tickets.Length == 0)
                throw new JsonException();
        }
        throw new JsonException();
    }

    private async Task<string?> DutyKeyAsync(ulong actor, Guid instance)
    {
        var response = await _get(actor, "session");
        if (response.Status == HttpStatusCode.Forbidden)
            return null;
        if (response.Status != HttpStatusCode.OK)
            throw new HttpRequestException();

        var session = JsonSerializer.Deserialize<DutySession>(response.Body, DutyJson) ?? throw new JsonException();
        return session.Instance == instance && session.Access?.Tickets == true ? session.DutyKey : null;
    }

    private static string? DutyChanges(Shift shift, DutyFeed current)
    {
        var previous = shift.Baseline!;
        var opened = 0;
        var messages = 0;
        var assigned = 0;
        foreach (var (id, ticket) in current.Tickets)
        {
            if (ticket.Claimed && ticket.Owner != shift.Key)
                continue;

            // CMU14: lobby tickets survive the first round start. Later restarts reuse numbers.
            var old = previous.Tickets.GetValueOrDefault(id);
            if (old?.OpenedAt != ticket.OpenedAt ||
                current.Round != previous.Round && !(previous.Round == 0 && current.Round > 0))
                old = null;

            if (ticket.Claimed && old?.Owner != ticket.Owner)
                assigned++;
            if (!ticket.Waiting)
                continue;
            if (!ticket.Claimed && (old == null || old.Claimed))
                opened++;
            else if (old != null && ticket.LastPlayerAt != null && old.LastPlayerAt != ticket.LastPlayerAt)
                messages++;
        }

        if (opened + messages + assigned == 0)
            return null;

        var changes = new List<string>(3);
        if (opened > 0)
            changes.Add($"Ждут ответа в общей очереди — **{opened}**");
        if (messages > 0)
            changes.Add($"Повторные сообщения в обращениях — **{messages}**");
        if (assigned > 0)
            changes.Add($"Назначено тебе — **{assigned}**");
        return $"**RuCM · {Modules.NexusLabels.RoundLabel(current.Round)}**\n" + string.Join("\n", changes);
    }

    private async Task<bool> DeliverDutyAsync(ulong actor, Shift shift, string message)
    {
        var remaining = shift.Until - _clock.GetUtcNow();
        if (shift.Stop.IsCancellationRequested || remaining <= TimeSpan.Zero)
            return false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(shift.Stop.Token);
        limit.CancelAfter(remaining);
        if (await _dm(actor, message, limit.Token))
            return true;
        EndShift(actor, shift, blocked: true);
        return false;
    }

    private async Task DutyLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20), _clock);
        while (await timer.WaitForNextTickAsync())
        {
            if (_connected())
                await PollDutyAsync();
        }
    }

    internal async Task PollDutyAsync()
    {
        KeyValuePair<ulong, Shift>[] active;
        lock (_dutyLock)
        {
            ExpireShifts();
            active = _shifts.Where(pair => pair.Value.Baseline != null).ToArray();
        }
        if (active.Length == 0)
            return;

        var source = active[0];
        DutyFeed? feed;
        try
        {
            feed = await ReadDutyAsync(source.Key);
            if (feed == null)
            {
                EndShift(source.Key, source.Value);
                return;
            }
        }
        catch (Exception ex) when (NotificationError(ex))
        {
            lock (_dutyLock)
                foreach (var (_, shift) in active)
                    shift.Notice = "Не удалось обновить очередь. Nexus повторит проверку автоматически.";
            return;
        }

        foreach (var (actor, shift) in active)
        {
            if (shift.Stop.IsCancellationRequested || shift.Until <= _clock.GetUtcNow())
                continue;
            if (feed.Instance != shift.Baseline!.Instance)
            {
                EndShift(actor, shift);
                continue;
            }
            try
            {
                var changes = DutyChanges(shift, feed);
                if (changes != null && shift.NextAlert > _clock.GetUtcNow())
                    continue;

                // Check the recipient, independently of the staff member used to read the queue.
                if (changes != null || shift.CheckAt <= _clock.GetUtcNow())
                {
                    if (await DutyKeyAsync(actor, feed.Instance) != shift.Key)
                    {
                        EndShift(actor, shift);
                        continue;
                    }
                    shift.CheckAt = _clock.GetUtcNow().AddMinutes(5);
                }

                if (changes != null)
                {
                    shift.NextAlert = _clock.GetUtcNow().AddMinutes(1);
                    if (!await DeliverDutyAsync(actor, shift, $"{changes}\nОткрыть очередь на сервере RuCM — {PanelCommand}"))
                        continue;
                }

                lock (_dutyLock)
                {
                    shift.Baseline = feed;
                    shift.Notice = null;
                }
            }
            catch (Exception ex) when (NotificationError(ex))
            {
                lock (_dutyLock)
                    shift.Notice = "Доставка задерживается. Nexus повторит проверку автоматически.";
            }
        }
    }
}

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Discord;
using Discord.Net;
using Discord.WebSocket;

namespace Content.DiscordBot;

public sealed partial class NexusSubscriptions
{
    private readonly Func<ulong, string, Task<(HttpStatusCode Status, string Body)>> _get;
    private readonly Func<ulong, string, CancellationToken, Task<bool>> _dm;
    private readonly Func<bool> _connected;
    private readonly TimeProvider _clock;
    private readonly string? _file;
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Lazy<Task> _load;
    private readonly Dictionary<ulong, Subscription> _states = new();
    private readonly Dictionary<ulong, CancellationTokenSource> _sending = new();
    private const int Capacity = 128;
    private int _started;
    private string PanelCommand { get; set; } = "/nexus panel";

    public NexusSubscriptions(DiscordSocketClient client, NexusGateway gateway)
        : this(TimeProvider.System, (actor, path) => gateway.SendAsync(actor, path),
            (actor, text, token) => SendDmAsync(client, gateway.Guild, actor, text, token),
            Environment.GetEnvironmentVariable("RUCM_NEXUS_SUBSCRIPTIONS_FILE"),
            () => client.ConnectionState == ConnectionState.Connected)
    {
    }

    internal NexusSubscriptions(TimeProvider clock, Func<ulong, string, Task<(HttpStatusCode Status, string Body)>> get,
        Func<ulong, string, CancellationToken, Task<bool>> dm, string? file = null, Func<bool>? connected = null)
    {
        _load = new Lazy<Task>(LoadAsync);
        _clock = clock;
        _get = get;
        _dm = dm;
        _connected = connected ?? (() => true);
        _file = !string.IsNullOrWhiteSpace(file) && Path.IsPathFullyQualified(file) ? file : null;
    }

    internal void Start(ulong? commandId = null)
    {
        if (commandId is > 0)
            PanelCommand = $"</nexus panel:{commandId}>";
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;
        _ = Task.Run(DutyLoopAsync);
        if (_file != null)
            _ = Task.Run(PollAsync);
    }

    private static async Task<bool> SendDmAsync(DiscordSocketClient client, ulong guild, ulong actor, string text,
        CancellationToken token)
    {
        // Check current guild membership through REST, never a cached or arbitrary Discord user.
        var options = new RequestOptions { CancelToken = token, Timeout = 8000, RetryMode = RetryMode.AlwaysFail };
        try
        {
            token.ThrowIfCancellationRequested();
            var member = await client.Rest.GetGuildUserAsync(guild, actor, options);
            if (member == null || member.Id != actor || member.GuildId != guild)
                return false;

            var channel = await member.CreateDMChannelAsync(options);
            token.ThrowIfCancellationRequested();
            await channel.SendMessageAsync(text, options: options, allowedMentions: AllowedMentions.None);
            return true;
        }
        catch (HttpException ex) when (ex.HttpCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    private static bool NotificationError(Exception ex) =>
        ex is JsonException or HttpRequestException or OperationCanceledException or IOException or
            UnauthorizedAccessException or HttpException or TimeoutException or InvalidOperationException or ArgumentException;

    internal async Task<NexusPreferences> PreferencesAsync(ulong actor, string? watchKey = null)
    {
        var (until, notice) = DutyStatus(actor);
        if (_file == null)
            return new(DutyUntil: until, DutyNotice: notice);

        await _load.Value;
        await _gate.WaitAsync();
        try
        {
            var subscription = _states.GetValueOrDefault(actor);
            if (watchKey != null && subscription?.WatchKey != null && subscription.WatchKey != watchKey)
            {
                await RetireAsync(actor);
                subscription = null;
            }
            return new(true, subscription?.Personal == true,
                subscription?.Role is { Length: > 0 } role ? role : null, until, notice,
                subscription?.Watch, watchKey);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<string> ConfigureAsync(ulong actor, bool enabled, string role = "", string? watchKey = null) =>
        ConfigurePersonalAsync(actor, enabled, role.Trim(), watchKey);

    internal Task<string> TrackRoleAsync(ulong actor, string? role, string? watchKey = null) =>
        ConfigurePersonalAsync(actor, null, role?.Trim() ?? "", watchKey);

    private async Task<string> ConfigurePersonalAsync(ulong actor, bool? enabled, string role, string? watchKey)
    {
        if (_file == null)
            return "Личные уведомления пока отключены на сервере.";
        if (role.Length > 120 || role.Any(char.IsControl))
            return "Выбери роль в разделе «Допуск к ролям».";

        await _load.Value;
        try
        {
            Subscription? previous;
            await _gate.WaitAsync();
            try
            {
                previous = _states.GetValueOrDefault(actor);
            }
            finally
            {
                _gate.Release();
            }

            // Changing a role reminder must not opt the player into ticket or penalty notifications.
            var personal = enabled ?? (previous?.Personal == true);
            if (enabled == true && role.Length == 0)
                role = previous?.Role ?? "";
            Subscription? next = null;
            var status = enabled == false ? "Уведомления об обращениях и наказаниях отключены." : "Напоминание о роли отключено.";
            if (previous?.WatchKey != null && watchKey != null && previous.WatchKey != watchKey)
                return "Привязка изменилась. Открой панель заново.";
            if (enabled == false || enabled == null && role.Length == 0)
            {
                if (previous != null && (personal || role.Length > 0 || previous.Watch != null))
                    next = previous with
                    {
                        Personal = personal, Role = role, WatchKey = watchKey ?? previous.WatchKey,
                        Baseline = previous.Baseline with { TimeReady = role.Length > 0 && previous.Baseline.TimeReady },
                    };
            }
            else if (personal || role.Length > 0)
            {
                // Toggling personal alerts must not consume a pending role notification.
                var ready = role.Length == 0 ? false :
                    enabled != null && previous?.Role == role ? previous.Baseline.TimeReady :
                    await RoleReadyAsync(actor, role);
                if (ready == null)
                    return "Не удалось проверить требования роли. Выбери роль с требованиями по времени.";
                if (ready.Value && enabled == null)
                    return "Требования по времени уже выполнены. Подписки не изменились.";

                var baseline = previous?.Baseline ?? new Snapshot("", "", false);
                if (personal && previous?.Personal != true)
                {
                    var current = await PersonalSnapshotAsync(actor);
                    if (current == null)
                        return "Не удалось получить личные данные. Проверь привязку и доступность игры.";
                    baseline = current;
                }

                if ((previous == null || previous.RetryAfter > _clock.GetUtcNow()) &&
                    !await _dm(actor, $"**RuCM · Проверка уведомлений**\nНастройки доступны через {PanelCommand} на сервере RuCM.",
                        CancellationToken.None))
                    return "Открой личные сообщения от участников сервера RuCM и повтори настройку.";

                next = new Subscription(role, baseline with { TimeReady = ready.Value }, DateTimeOffset.MinValue, personal,
                    previous?.Watch, previous?.Observed, watchKey ?? previous?.WatchKey);
                status = enabled == null
                    ? "Сообщу в личных сообщениях, когда будут выполнены требования по времени."
                    : "Личные уведомления включены.";
            }

            return await SetSubscriptionAsync(actor, previous, next, status);
        }
        catch (Exception ex) when (NotificationError(ex))
        {
            return "Не удалось изменить личные уведомления. Повтори попытку позже.";
        }
    }

    private sealed record Seen(int Round, bool Map, bool Job, bool RoundAnnounced = true);
    private sealed record Opening(string Id, string Name, bool Open);
    private sealed record LiveFeed(string WatchKey, int Round, string Phase, string? Map, string? MapName, Opening[] Jobs);

    private async Task<string> SetSubscriptionAsync(ulong actor, Subscription? previous, Subscription? next, string status)
    {
        await _gate.WaitAsync();
        try
        {
            if (!ReferenceEquals(_states.GetValueOrDefault(actor), previous))
                return "Настройки изменились. Обнови панель и повтори выбор.";
            if (next != null && previous == null && _states.Count >= Capacity)
                return "Достигнут лимит личных подписок.";
            await SaveAsync(actor, next);
            _sending.GetValueOrDefault(actor)?.Cancel();
            return status;
        }
        finally
        {
            _gate.Release();
        }
    }

    // Called with the preferences lock held. Never transfer reminders between linked accounts.
    private async Task RetireAsync(ulong actor)
    {
        _sending.GetValueOrDefault(actor)?.Cancel();
        _states.Remove(actor);
        await SaveAsync(actor, null);
    }

    private async Task<(bool Unlinked, LiveFeed? Feed)> LiveAsync(ulong actor, string? job)
    {
        var response = await _get(actor, "server/live?job=" + Uri.EscapeDataString(job ?? ""));
        if (response.Status != HttpStatusCode.OK)
            return (response.Status == HttpStatusCode.Forbidden, null);
        var feed = JsonSerializer.Deserialize<LiveFeed>(response.Body, DutyJson);
        return (false, feed is { WatchKey.Length: > 0, Jobs: not null, Phase: "lobby" or "round" or "end" } ? feed : null);
    }

    internal async Task<string> WatchAsync(ulong actor, string action, string? id, string? name, string? watchKey)
    {
        if (_file == null)
            return "Личные уведомления пока отключены на сервере.";
        if (action is "watch-map" or "watch-job" &&
            (id is not { Length: > 0 and <= 120 } || id.Any(char.IsControl) || string.IsNullOrWhiteSpace(name)))
            return "Выбери пункт в каталоге заново.";

        await _load.Value;
        try
        {
            Subscription? previous;
            await _gate.WaitAsync();
            try
            {
                previous = _states.GetValueOrDefault(actor);
            }
            finally
            {
                _gate.Release();
            }

            var current = previous?.Watch ?? new NexusWatch();
            var next = action switch
            {
                "watch-round-on" => current with { Round = true },
                "watch-round-off" => current with { Round = false },
                "watch-map" => current with { Map = id, MapName = Modules.NexusPanel.Limit(name, 80) },
                "watch-map-off" => current with { Map = null, MapName = null },
                "watch-job" => current with { Job = id, JobName = Modules.NexusPanel.Limit(name, 80) },
                "watch-job-off" => current with { Job = null, JobName = null },
                "watch-off" => new NexusWatch(),
                _ => throw new ArgumentException(nameof(action)),
            };
            if (previous?.WatchKey != null && watchKey != null && previous.WatchKey != watchKey)
                return "Привязка изменилась. Открой панель заново.";
            if (action.EndsWith("-off", StringComparison.Ordinal))
            {
                var keep = previous != null && (previous.Personal || previous.Role.Length > 0 || next.Any);
                var remaining = keep ? previous! with
                {
                    Watch = next.Any ? next : null, Observed = next.Any ? previous.Observed : null,
                } : null;
                return await SetSubscriptionAsync(actor, previous, remaining, "Настройки уведомлений обновлены.");
            }

            var (_, live) = await LiveAsync(actor, next.Job);
            if (live == null || watchKey != null && watchKey != live.WatchKey ||
                previous?.WatchKey != null && previous.WatchKey != live.WatchKey)
                return "Не удалось проверить привязку. Открой панель заново.";
            if (action == "watch-job" && !live.Jobs.Any(job => job.Id == id))
                return "Эта должность недоступна. Выбери другую в разделе «Сервер».";

            if ((previous == null || previous.RetryAfter > _clock.GetUtcNow()) &&
                !await _dm(actor, $"**RuCM · Проверка уведомлений**\nНастройки доступны через {PanelCommand} на сервере RuCM.",
                    CancellationToken.None))
                return "Открой личные сообщения от участников сервера RuCM и повтори настройку.";

            // Seed only new watches. A different pending alert still belongs to the next poll.
            var observed = previous?.Observed;
            if (live.Phase == "round" && live.Round > 0)
            {
                if (observed?.Round != live.Round)
                    observed = new Seen(live.Round, false, false, false);
                observed = observed with
                {
                    RoundAnnounced = next.Round && (!current.Round || observed.RoundAnnounced),
                    Map = next.Map == current.Map ? observed.Map : next.Map != null && next.Map == live.Map,
                    Job = next.Job == current.Job ? observed.Job : live.Jobs.Any(job => job.Id == next.Job && job.Open),
                };
            }
            var saved = (previous ?? new Subscription("", new Snapshot("", "", false), default, false)) with
            {
                Watch = next, WatchKey = live.WatchKey, Observed = observed, RetryAfter = DateTimeOffset.MinValue,
            };
            var status = action switch
            {
                "watch-round-on" => "Сообщу о старте следующего раунда и всех последующих.",
                "watch-map" => $"Сообщу, когда начнётся раунд на карте «{Modules.NexusLabels.SafeText(name, 70)}».",
                _ when live.Jobs.Any(job => job.Id == id && job.Open) =>
                    "Место уже есть. Напишу о свободном месте в следующем раунде.",
                _ => "Сообщу, когда появится свободное место. Не чаще раза за раунд.",
            };
            return await SetSubscriptionAsync(actor, previous, saved, status);
        }
        catch (Exception ex) when (NotificationError(ex))
        {
            return "Не удалось сохранить подписку. Повтори попытку позже.";
        }
    }

    // Keep one high-water mark per public event per round. Slot counts may oscillate during late join.
    private static Seen? Observe(NexusWatch watch, Seen? previous, LiveFeed live, List<string> changes)
    {
        if (live.Phase != "round" || live.Round <= 0)
            return previous;
        var newRound = previous?.Round != live.Round;
        var seen = newRound ? new Seen(live.Round, false, false) : previous!;
        var map = watch.Map != null && watch.Map == live.Map && !seen.Map;
        var job = watch.Job == null || seen.Job ? null : live.Jobs.FirstOrDefault(row => row.Id == watch.Job && row.Open);
        if ((newRound || !seen.RoundAnnounced) && watch.Round || map)
        {
            var where = live.MapName == null ? "" : $" · **{Modules.NexusLabels.SafeText(live.MapName, 80)}**";
            changes.Add($"Начался раунд №{live.Round}{where}.");
        }
        if (job != null)
            changes.Add($"Раунд №{live.Round} · Есть место на должность **{Modules.NexusLabels.SafeText(job.Name, 80)}**. Место не зарезервировано.");
        return seen with { Map = seen.Map || map, Job = seen.Job || job != null, RoundAnnounced = true };
    }

    private async Task LoadAsync()
    {
        try
        {
            var file = new FileInfo(_file!);
            if (file is { Exists: true, Length: <= 600_000 })
            {
                var saved = JsonSerializer.Deserialize<Dictionary<ulong, Subscription>>(await File.ReadAllTextAsync(_file!));
                if (saved != null)
                {
                    foreach (var (user, state) in saved.Take(Capacity))
                        if (state is { Baseline: not null, Role.Length: <= 120 })
                            _states.TryAdd(user, state);
                }
            }
        }
        catch (Exception ex) when (NotificationError(ex))
        {
            await Logger.Info($"Nexus subscriptions load error ({ex.GetType().Name}).");
        }
    }

    private async Task PollAsync()
    {
        await _load.Value;
        var cursor = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2), _clock);
        while (await timer.WaitForNextTickAsync())
        {
            if (!_connected())
                continue;

            ulong actor;
            await _gate.WaitAsync();
            try
            {
                if (_states.Count == 0)
                    continue;
                // Small groups don't need to load a full character profile every two seconds.
                timer.Period = TimeSpan.FromSeconds(Math.Max(2, 20 / _states.Count));
                cursor %= _states.Count;
                actor = _states.Keys.ElementAt(cursor++);
            }
            finally
            {
                _gate.Release();
            }

            try
            {
                await NotifyIfChanged(actor);
            }
            catch (Exception ex) when (NotificationError(ex))
            {
                await Logger.Info($"Nexus notification skipped ({ex.GetType().Name}).");
            }
        }
    }

    internal async Task NotifyIfChanged(ulong actor)
    {
        Subscription? previous;
        await _gate.WaitAsync();
        try
        {
            previous = _states.GetValueOrDefault(actor);
        }
        finally
        {
            _gate.Release();
        }
        if (previous == null || previous.RetryAfter > _clock.GetUtcNow())
            return;

        var changes = new List<string>(5);
        var observed = previous.Observed;
        if (previous.Watch != null)
        {
            var (unlinked, live) = await LiveAsync(actor, previous.Watch.Job);
            if (unlinked || live != null && live.WatchKey != previous.WatchKey)
            {
                await SetSubscriptionAsync(actor, previous, null, "");
                return;
            }
            if (live == null)
                return;
            observed = Observe(previous.Watch, observed, live, changes);
        }

        var fresh = previous.Personal ? await PersonalSnapshotAsync(actor, previous.Baseline) : previous.Baseline;
        if (fresh == null)
            return;
        var ready = previous.Role.Length > 0 ? await RoleReadyAsync(actor, previous.Role) : false;
        fresh = fresh with { TimeReady = ready ?? previous.Baseline.TimeReady };
        if (fresh == previous.Baseline && observed == previous.Observed)
            return;

        if (previous.Personal && fresh.Ticket.Length > 0 && fresh.Ticket != previous.Baseline.Ticket)
            changes.Add("В твоём обращении есть изменения. Открой «Мой ахелп».");
        if (previous.Personal && fresh.Penalties != previous.Baseline.Penalties)
            changes.Add("В истории наказаний есть изменения. Открой «Наказания».");
        if (fresh.TimeReady && !previous.Baseline.TimeReady)
            changes.Add("Требования по времени для выбранной роли выполнены. Проверь «Допуск к ролям».");

        if (changes.Count > 0 && previous.WatchKey != null && (previous.Personal || previous.Role.Length > 0))
        {
            var actorSession = await _get(actor, "session");
            if (actorSession.Status != HttpStatusCode.OK)
                return;
            using var session = JsonDocument.Parse(actorSession.Body);
            if (Modules.NexusCards.Text(session.RootElement, "watchKey") is not { Length: > 0 } key)
                return;
            if (key != previous.WatchKey)
            {
                await SetSubscriptionAsync(actor, previous, null, "");
                return;
            }
        }

        // A slow DM must not block opening another user's panel. A settings change cancels delivery.
        using var sending = new CancellationTokenSource();
        await _gate.WaitAsync();
        try
        {
            if (!ReferenceEquals(_states.GetValueOrDefault(actor), previous) || !_sending.TryAdd(actor, sending))
                return;
        }
        finally
        {
            _gate.Release();
        }

        Subscription? next = null;
        try
        {
            var delivered = changes.Count == 0 || await _dm(actor,
                string.Join("\n", changes) + $"\nОткрой {PanelCommand} на сервере RuCM.", sending.Token);
            next = delivered
                ? previous with { Baseline = fresh, Observed = observed, RetryAfter = DateTimeOffset.MinValue }
                : previous with { RetryAfter = _clock.GetUtcNow().AddHours(6) };
        }
        finally
        {
            await _gate.WaitAsync();
            try
            {
                _sending.Remove(actor);
                if (next != null && ReferenceEquals(_states.GetValueOrDefault(actor), previous))
                {
                    // Keep the new fingerprint even if persisting it fails after Discord accepted the DM.
                    _states[actor] = next;
                    await SaveAsync(actor, next);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    private async Task<Snapshot?> PersonalSnapshotAsync(ulong actor, Snapshot? previous = null)
    {
        // Initial opt-in needs both baselines. During polling, retry only the failed source's changes.
        async Task<string?> ReadAsync(string route, bool ticket, string? fallback)
        {
            try
            {
                var response = await _get(actor, route);
                if (response.Status == HttpStatusCode.OK)
                    return VisibleFingerprint(response.Body, ticket);
                return (int) response.Status >= 500 || response.Status is HttpStatusCode.RequestTimeout
                    or HttpStatusCode.TooManyRequests ? fallback : null;
            }
            catch (Exception ex) when (ex is HttpRequestException { StatusCode: null } or TimeoutException
                or TaskCanceledException or JsonException)
            {
                return fallback;
            }
        }

        var ticket = await ReadAsync("tickets/self", true, previous?.Ticket);
        if (ticket == null)
            return null;
        var penalties = await ReadAsync("penalties/self", false, previous?.Penalties);
        return penalties == null ? null : new Snapshot(ticket, penalties, false);
    }

    private async Task<bool?> RoleReadyAsync(ulong actor, string role)
    {
        var progress = await _get(actor, "profile/progress?role=" + Uri.EscapeDataString(role));
        if (progress.Status != HttpStatusCode.OK)
            return null;

        using var data = JsonDocument.Parse(progress.Body);
        var tests = Modules.NexusCards.Property(data.RootElement, "requirements");
        if (tests.ValueKind != JsonValueKind.Array || tests.GetArrayLength() == 0)
            return null;
        return tests.EnumerateArray().All(test => Modules.NexusCards.Property(test, "met").ValueKind == JsonValueKind.True);
    }

    // Server restarts, round numbers and staff-only metadata are not player notifications.
    internal static string VisibleFingerprint(string json, bool ticket)
    {
        using var data = JsonDocument.Parse(json);
        var root = data.RootElement;
        if (ticket && Modules.NexusCards.Property(root, "ticket").ValueKind != JsonValueKind.Object)
            return "";
        var fields = root.EnumerateObject().Where(p => ticket
            ? p.Name is "ticket" or "history"
            : p.Name is "total" or "appeal" or "penalties");
        return Fingerprint(JsonSerializer.Serialize(fields.ToDictionary(p => p.Name, p => p.Value)));
    }

    private async Task SaveAsync(ulong actor, Subscription? next)
    {
        var updated = new Dictionary<ulong, Subscription>(_states);
        if (next == null)
            updated.Remove(actor);
        else
            updated[actor] = next;

        var directory = Path.GetDirectoryName(_file!);
        if (directory != null)
            Directory.CreateDirectory(directory);

        var temporary = _file + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(updated));
        File.Move(temporary, _file!, overwrite: true);
        if (next == null)
            _states.Remove(actor);
        else
            _states[actor] = next;
    }

    private static string Fingerprint(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record Snapshot(string Ticket, string Penalties, bool TimeReady);
    private sealed record Subscription(string Role, Snapshot Baseline, DateTimeOffset RetryAfter, bool Personal = true,
        NexusWatch? Watch = null, Seen? Observed = null, string? WatchKey = null);
}

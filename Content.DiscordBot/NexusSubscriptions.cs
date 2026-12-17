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

    internal async Task<NexusPreferences> PreferencesAsync(ulong actor)
    {
        var (until, notice) = DutyStatus(actor);
        if (_file == null)
            return new(DutyUntil: until, DutyNotice: notice);

        await _load.Value;
        await _gate.WaitAsync();
        try
        {
            var subscription = _states.GetValueOrDefault(actor);
            return new(true, subscription?.Personal == true,
                subscription?.Role is { Length: > 0 } role ? role : null, until, notice);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<string> ConfigureAsync(ulong actor, bool enabled, string role = "") =>
        ConfigurePersonalAsync(actor, enabled, enabled ? role.Trim() : "");

    internal Task<string> TrackRoleAsync(ulong actor, string? role) =>
        ConfigurePersonalAsync(actor, null, role?.Trim() ?? "");

    private async Task<string> ConfigurePersonalAsync(ulong actor, bool? enabled, string role)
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
            Subscription? next = null;
            var status = enabled == false ? "Все личные уведомления отключены." : "Напоминание о роли отключено.";
            if (enabled == null && role.Length == 0 && personal)
                next = previous! with { Role = "", Baseline = previous.Baseline with { TimeReady = false } };
            else if (personal || role.Length > 0)
            {
                var ready = role.Length > 0 ? await RoleReadyAsync(actor, role) : false;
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

                next = new Subscription(role, baseline with { TimeReady = ready.Value }, DateTimeOffset.MinValue, personal);
                status = enabled == null
                    ? "Сообщу в личных сообщениях, когда будут выполнены требования по времени."
                    : "Личные уведомления включены.";
            }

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
        catch (Exception ex) when (NotificationError(ex))
        {
            return "Не удалось изменить личные уведомления. Повтори попытку позже.";
        }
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

        var fresh = previous.Personal ? await PersonalSnapshotAsync(actor) : previous.Baseline;
        if (fresh == null)
            return;
        var ready = previous.Role.Length > 0 ? await RoleReadyAsync(actor, previous.Role) : false;
        fresh = fresh with { TimeReady = ready ?? previous.Baseline.TimeReady };
        if (fresh == previous.Baseline)
            return;

        var changes = new List<string>(3);
        if (previous.Personal && fresh.Ticket.Length > 0 && fresh.Ticket != previous.Baseline.Ticket)
            changes.Add("В твоём обращении есть изменения. Открой «Мой ахелп».");
        if (previous.Personal && fresh.Penalties != previous.Baseline.Penalties)
            changes.Add("В истории наказаний есть изменения. Открой «Наказания».");
        if (fresh.TimeReady && !previous.Baseline.TimeReady)
            changes.Add("Требования по времени для выбранной роли выполнены. Проверь «Допуск к ролям».");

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
                ? previous with { Baseline = fresh, RetryAfter = DateTimeOffset.MinValue }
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

    private async Task<Snapshot?> PersonalSnapshotAsync(ulong actor)
    {
        var ticket = await _get(actor, "tickets/self");
        if (ticket.Status != HttpStatusCode.OK)
            return null;
        var penalties = await _get(actor, "penalties/self");
        if (penalties.Status != HttpStatusCode.OK)
            return null;

        return new Snapshot(VisibleFingerprint(ticket.Body, ticket: true), VisibleFingerprint(penalties.Body, ticket: false), false);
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
    private sealed record Subscription(string Role, Snapshot Baseline, DateTimeOffset RetryAfter, bool Personal = true);
}

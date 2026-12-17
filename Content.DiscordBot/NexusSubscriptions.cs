using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Discord;
using Discord.Net;
using Discord.WebSocket;

namespace Content.DiscordBot;

public sealed class NexusSubscriptions
{
    private readonly DiscordSocketClient _client;
    private readonly NexusGateway _gateway;
    private readonly string? _file;
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Lazy<Task> _load;
    private readonly Dictionary<ulong, Subscription> _states = new();
    private const int Capacity = 128;
    private int _started;

    public NexusSubscriptions(DiscordSocketClient client, NexusGateway gateway)
    {
        _load = new Lazy<Task>(LoadAsync);
        _client = client;
        _gateway = gateway;
        var file = Environment.GetEnvironmentVariable("RUCM_NEXUS_SUBSCRIPTIONS_FILE");
        _file = !string.IsNullOrWhiteSpace(file) && Path.IsPathFullyQualified(file) ? file : null;
    }

    internal void Start()
    {
        if (_file != null && Interlocked.Exchange(ref _started, 1) == 0)
            _ = Task.Run(PollAsync);
    }

    public async Task<string> ConfigureAsync(ulong actor, bool enabled, string role)
    {
        if (_file == null)
            return "Личные уведомления пока отключены на сервере.";
        if (role.Length > 120 || role.Any(char.IsControl))
            return "Введите корректный ID роли.";

        await _load.Value;
        await _gate.WaitAsync();
        try
        {
            if (!enabled)
            {
                _states.Remove(actor);
                await SaveAsync();
                return "Личные уведомления отключены.";
            }

            if (!_states.ContainsKey(actor) && _states.Count >= Capacity)
                return "Достигнут лимит подписок.";

            var initial = await GetSnapshotAsync(actor, role);
            if (initial == null)
                return "Проверьте привязку аккаунта, доступность игры и ID выбранной роли.";

            _states[actor] = new Subscription(role, initial, DateTimeOffset.MinValue);
            await SaveAsync();
            return "Личные уведомления включены. Новые события будут приходить в личные сообщения.";
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return "Подписку не удалось сохранить. Проверьте доступность Nexus и повторите позже.";
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task LoadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var file = new FileInfo(_file!);
            if (file is { Exists: true, Length: <= 600_000 })
            {
                var saved = JsonSerializer.Deserialize<Dictionary<ulong, Subscription>>(await File.ReadAllTextAsync(_file!));
                if (saved != null)
                {
                    foreach (var (user, state) in saved.Take(Capacity))
                        _states.TryAdd(user, state);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            await Logger.Info($"Nexus subscriptions load error ({ex.GetType().Name}).");
        }
        finally
        {
            _gate.Release();
        }

    }

    private async Task PollAsync()
    {
        await _load.Value;
        var cursor = 0;
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (_client.ConnectionState != ConnectionState.Connected)
                continue;

            KeyValuePair<ulong, Subscription>? current = null;
            await _gate.WaitAsync();
            try
            {
                if (_states.Count > 0)
                {
                    cursor %= _states.Count;
                    current = _states.ElementAt(cursor++);
                }
            }
            finally
            {
                _gate.Release();
            }

            if (current is not { } entry || entry.Value.RetryAfter > DateTimeOffset.UtcNow)
                continue;

            try
            {
                await NotifyIfChanged(entry.Key, entry.Value);
            }
            catch (Exception ex) when (ex is JsonException or HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or HttpException)
            {
                await Logger.Info($"Nexus notification skipped ({ex.GetType().Name}).");
            }
        }
    }

    private async Task NotifyIfChanged(ulong actor, Subscription previous)
    {
        var fresh = await GetSnapshotAsync(actor, previous.Role);
        if (fresh == null || fresh == previous.Baseline)
            return;

        var changes = new List<string>(3);
        if (fresh.Ticket.Length > 0 && fresh.Ticket != previous.Baseline.Ticket)
            changes.Add("В твоём обращении есть изменения. Открой /nexus my-ticket на сервере RuCM.");
        if (fresh.Penalties != previous.Baseline.Penalties)
            changes.Add("В истории наказаний есть изменения. Открой /nexus penalties на сервере RuCM.");
        if (fresh.TimeReady && !previous.Baseline.TimeReady)
            changes.Add("Требования по времени для выбранной роли выполнены. Открой «Допуск к ролям» в /nexus profile.");

        await _gate.WaitAsync();
        try
        {
            if (_states.GetValueOrDefault(actor) != previous)
                return;

            if (changes.Count > 0)
            {
                var guild = _client.GetGuild(_gateway.Guild);
                var user = guild == null ? null : await ((IGuild) guild).GetUserAsync(actor, CacheMode.AllowDownload);
                if (user == null)
                {
                    _states[actor] = previous with { RetryAfter = DateTimeOffset.UtcNow.AddHours(6) };
                    await SaveAsync();
                    return;
                }

                try
                {
                    var channel = await user.CreateDMChannelAsync();
                    await channel.SendMessageAsync(string.Join("\n", changes), allowedMentions: AllowedMentions.None);
                }
                catch (HttpException ex) when (ex.HttpCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                {
                    _states[actor] = previous with { RetryAfter = DateTimeOffset.UtcNow.AddHours(6) };
                    await SaveAsync();
                    return;
                }
            }

            _states[actor] = previous with { Baseline = fresh, RetryAfter = DateTimeOffset.MinValue };
            await SaveAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Snapshot?> GetSnapshotAsync(ulong actor, string role)
    {
        var ticket = await _gateway.SendAsync(actor, "tickets/self");
        var penalties = await _gateway.SendAsync(actor, "penalties/self");
        if (ticket.Status != HttpStatusCode.OK || penalties.Status != HttpStatusCode.OK)
            return null;

        var ready = false;
        if (role.Length > 0)
        {
            var progress = await _gateway.SendAsync(actor, "profile/progress?role=" + Uri.EscapeDataString(role));
            if (progress.Status != HttpStatusCode.OK)
                return null;

            using var data = JsonDocument.Parse(progress.Body);
            if (data.RootElement.TryGetProperty("requirements", out var requirements) && requirements.ValueKind == JsonValueKind.Array)
            {
                var tests = requirements.EnumerateArray().ToArray();
                ready = tests.Length > 0 && tests.All(test => test.TryGetProperty("met", out var met) && met.ValueKind == JsonValueKind.True);
            }
        }

        return new Snapshot(VisibleFingerprint(ticket.Body, ticket: true), VisibleFingerprint(penalties.Body, ticket: false), ready);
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

    private async Task SaveAsync()
    {
        var directory = Path.GetDirectoryName(_file!);
        if (directory != null)
            Directory.CreateDirectory(directory);

        var temporary = _file + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(_states));
        File.Move(temporary, _file!, overwrite: true);
    }

    private static string Fingerprint(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record Snapshot(string Ticket, string Penalties, bool TimeReady);
    private sealed record Subscription(string Role, Snapshot Baseline, DateTimeOffset RetryAfter);
}

using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Content.Server._RuMC14.Nexus;

/// <summary>Mirrors ticket status into an opt-in staff forum. The game remains the owner of the conversation.</summary>
internal sealed class NexusTicketForum : IDisposable
{
    private readonly Uri _webhook;
    private readonly string _state;
    private readonly TimeSpan _retention;
    private readonly Action<string> _warning;
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(5) };
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Channel<NexusTicketJournalLine> _queue =
        Channel.CreateBounded<NexusTicketJournalLine>(new BoundedChannelOptions(128) { SingleReader = true });
    private int _warned;

    private NexusTicketForum(Uri webhook, string state, TimeSpan retention, Action<string> warning)
    {
        _webhook = webhook;
        _state = state;
        _retention = retention;
        _warning = warning;
        _ = Task.Run(DispatchAsync);
    }

    public static NexusTicketForum? Create(string root, TimeSpan retention, Action<string> warning)
    {
        var configured = Environment.GetEnvironmentVariable("RUCM_NEXUS_AHELP_FORUM_WEBHOOK");
        if (string.IsNullOrWhiteSpace(configured))
            return null;

        if (!Uri.TryCreate(configured, UriKind.Absolute, out var endpoint) || endpoint.Scheme != "https" ||
            endpoint.Host != "discord.com" || !endpoint.IsDefaultPort ||
            endpoint.UserInfo.Length + endpoint.Query.Length + endpoint.Fragment.Length != 0)
        {
            warning("Nexus AHelp forum configuration is invalid.");
            return null;
        }

        var segments = endpoint.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length != 4 || segments[0] != "api" || segments[1] != "webhooks" ||
            !ulong.TryParse(segments[2], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id == 0 || segments[3].Length > 200 ||
            !segments[3].All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-'))
        {
            warning("Nexus AHelp forum requires a Discord webhook URL.");
            return null;
        }

        return new NexusTicketForum(endpoint, Path.Combine(root, id.ToString(CultureInfo.InvariantCulture)), retention, warning);
    }

    public void Queue(NexusTicketJournalLine status)
    {
        if (!_queue.Writer.TryWrite(status) && Interlocked.Exchange(ref _warned, 1) == 0)
            _warning("Nexus AHelp forum queue is full. Ticket history remains available in the archive.");
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _shutdown.Cancel();
    }

    private async Task DispatchAsync()
    {
        var cancel = _shutdown.Token;
        var nextPrune = DateTime.UtcNow;
        try
        {
            await foreach (var line in _queue.Reader.ReadAllAsync(cancel))
            {
                try
                {
                    Directory.CreateDirectory(_state);
                    if (DateTime.UtcNow >= nextPrune)
                    {
                        foreach (var path in Directory.EnumerateFiles(_state, "*.json"))
                        {
                            if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow - _retention)
                                File.Delete(path);
                        }

                        nextPrune = DateTime.UtcNow.AddHours(1);
                    }

                    await SendStatusAsync(line, cancel);
                    if (_queue.Reader.Count < 32)
                        Interlocked.Exchange(ref _warned, 0);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or JsonException ||
                                           ex is OperationCanceledException && !cancel.IsCancellationRequested)
                {
                    if (Interlocked.Exchange(ref _warned, 1) == 0)
                        _warning($"Nexus AHelp forum could not update a thread ({ex.GetType().Name}).");
                }
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
        finally
        {
            _http.Dispose();
            _shutdown.Dispose();
        }
    }

    private async Task SendStatusAsync(NexusTicketJournalLine line, CancellationToken cancel)
    {
        var file = Path.Combine(_state, $"{line.Round}-{line.TicketId}.json");
        ForumMessage? existing = null;
        if (File.Exists(file))
            existing = JsonSerializer.Deserialize<ForumMessage>(await File.ReadAllTextAsync(file, cancel));

        const string safeMentionsField = "allowed_mentions";
        var body = new Dictionary<string, object>
        {
            ["content"] = $"Ахелп №{line.TicketId} · раунд {line.Round}\nСтатус: {StatusName(line.Status)}\nДля переписки используйте `/nexus ticket` с UUID из `/nexus tickets`.",
            [safeMentionsField] = new { parse = Array.Empty<string>() },
        };

        var target = new UriBuilder(_webhook);
        if (existing == null)
        {
            body["thread_name"] = $"RuCM · {line.Round} · ахелп {line.TicketId}";
            target.Query = "wait=true";
        }
        else
        {
            target.Path = target.Path.TrimEnd('/') + "/messages/" + existing.Message;
            target.Query = "thread_id=" + existing.Thread;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var request = new HttpRequestMessage(existing == null ? HttpMethod.Post : HttpMethod.Patch, target.Uri)
                { Content = JsonContent.Create(body) };
            using var response = await _http.SendAsync(request, cancel);
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < 2)
            {
                var seconds = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 1;
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, .5, 10)), cancel);
                continue;
            }

            response.EnsureSuccessStatusCode();
            if (existing == null)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("channel_id", out var thread) || thread.ValueKind != JsonValueKind.String ||
                    !root.TryGetProperty("id", out var message) || message.ValueKind != JsonValueKind.String ||
                    !ulong.TryParse(thread.GetString(), out _) || !ulong.TryParse(message.GetString(), out _))
                    throw new JsonException("Discord did not return numeric thread and message IDs.");

                var posted = new ForumMessage(thread.GetString()!, message.GetString()!);

                var temporary = file + ".tmp";
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(posted), cancel);
                File.Move(temporary, file, overwrite: true);
            }
            else
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
            return;
        }
    }

    private static string StatusName(string? status) => status switch
    {
        "Open" => "Открыт",
        "Claimed" => "В работе",
        "Closed" => "Закрыт",
        _ => "Неизвестен",
    };

    private sealed record ForumMessage(string Thread, string Message);
}

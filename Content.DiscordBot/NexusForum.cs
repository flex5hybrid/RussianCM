using System.Globalization;
using System.Text.Json;
using Discord;
using Discord.WebSocket;

namespace Content.DiscordBot;

internal sealed record NexusForumEvent(string Cursor, Guid Instance, int Round, int Ticket, Guid Player,
    string PlayerName, DateTimeOffset Timestamp, string Kind, string? AuthorName, string? Text, string Status,
    string? ClaimedBy, bool Waiting, bool Acknowledged, string Version, int? PreviousRound = null, bool Answered = false);

internal sealed record NexusForumPost(Embed Card, MessageComponent? Controls = null);

internal sealed record NexusForumBinding(ulong Thread, ulong Header, Guid Instance, int Round, int Ticket, Guid Player);

internal interface INexusForumTransport
{
    Task<(ulong Thread, ulong Header)> CreateAsync(string title, NexusForumPost header, string marker,
        bool recover, CancellationToken cancel);
    Task SendAsync(ulong thread, NexusForumPost message, string marker, bool recover, CancellationToken cancel);
    Task UpdateHeaderAsync(NexusForumBinding binding, NexusForumPost header, CancellationToken cancel); // CMU14: the title is creation-only.
}

internal sealed class NexusForumSettings
{
    public required ulong Forum { get; init; }
    public required string Key { get; init; }
    public required string Directory { get; init; }
    public required HashSet<ulong> Roles { get; init; }
    public ulong? Tag { get; init; }
    public int Days { get; init; }

    internal static NexusForumSettings? Read(Func<string, string?> env, ulong guild)
    {
        const string prefix = "RUCM_NEXUS_AHELP_FORUM_";
        static ulong Id(string? value) => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && id != 0 && value == id.ToString(CultureInfo.InvariantCulture) ? id : throw new FormatException();
        if (string.IsNullOrWhiteSpace(env(prefix + "ID")) && string.IsNullOrWhiteSpace(env(prefix + "KEY")))
            return null;

        var forum = Id(env(prefix + "ID"));
        var key = env(prefix + "KEY");
        var directory = env(prefix + "STATE");
        var subscriptions = env("RUCM_NEXUS_SUBSCRIPTIONS_FILE");
        if (string.IsNullOrWhiteSpace(directory) && !string.IsNullOrWhiteSpace(subscriptions) &&
            Path.IsPathFullyQualified(subscriptions) && Path.GetDirectoryName(subscriptions) is { } parent)
            directory = Path.Combine(parent, "AHelpForum");
        var roles = (env(prefix + "ROLES") ?? "").Split(',', StringSplitOptions.TrimEntries).Select(Id).ToHashSet();
        if (key is not { Length: >= 32 and <= 200 } || key == env("RUCM_NEXUS_API_TOKEN") ||
            key.Any(c => c is < '!' or > '~' || c == ',') || roles.Contains(guild) || forum == guild ||
            string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) ||
            !int.TryParse(env("RUCM_NEXUS_AHELP_ARCHIVE_DAYS") ?? "30", out var days) || days is < 1 or > 365)
            throw new FormatException();
        return new NexusForumSettings
        {
            Forum = forum, Key = key, Directory = Path.GetFullPath(directory), Roles = roles, Days = days,
            Tag = env(prefix + "TAG_ID") is { Length: > 0 } tag ? Id(tag) : null,
        };
    }
}

internal sealed record NexusForumPage(NexusForumEvent[] Events, bool More, bool Gap)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        MaxDepth = 12,
    };

    internal static string Path(string? cursor)
    {
        const string route = "nexus/v1/forum/events";
        if (cursor == null)
            return route;
        if (!Guid.TryParseExact(cursor, "N", out _))
            throw new InvalidDataException();
        return route + "?cursor=" + cursor;
    }

    internal static NexusForumPage Read(byte[] data, string? cursor)
    {
        var page = JsonSerializer.Deserialize<NexusForumPage>(data, Json) ?? throw new JsonException();
        if (page.Events == null || page.Events.Length > 25 || page.More && page.Events.Length == 0)
            throw new JsonException();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (cursor != null)
            seen.Add(cursor);
        foreach (var e in page.Events)
        {
            if (e == null || !Guid.TryParseExact(e.Cursor, "N", out var id) || id == Guid.Empty || !seen.Add(e.Cursor) ||
                e.Instance == Guid.Empty || e.Player == Guid.Empty || e.Ticket <= 0 || e.Round < 0 ||
                e.PreviousRound != null && (e.PreviousRound != 0 || e.Round == 0 || e.Kind != "status") ||
                e.Kind is not ("status" or "system" or "player" or "staff" or "comment" or "acknowledge") ||
                e.Status is not ("Open" or "Claimed" or "Closed") || e.Timestamp == default ||
                string.IsNullOrWhiteSpace(e.PlayerName) || e.Text is { Length: > 48000 })
                throw new JsonException();
        }
        return page;
    }
}

internal sealed class NexusForum
{
    private readonly DiscordSocketClient _client;
    private readonly NexusGateway _gateway;
    private readonly NexusForumSettings _settings;
    private readonly NexusForumDelivery _delivery;
    private readonly NexusDiscordForum _transport;
    private int _started;

    private NexusForum(DiscordSocketClient client, NexusGateway gateway, NexusForumSettings settings)
    {
        _client = client;
        _gateway = gateway;
        _settings = settings;
        _transport = new NexusDiscordForum(client, gateway.Guild, settings);
        _delivery = new NexusForumDelivery(settings.Directory, gateway.Guild, settings.Forum, _transport, settings.Days);
    }

    internal static NexusForum? Create(DiscordSocketClient client, NexusGateway gateway)
    {
        try
        {
            var settings = NexusForumSettings.Read(Environment.GetEnvironmentVariable, gateway.Guild);
            return settings == null ? null : new(client, gateway, settings);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Console.Error.WriteLine($"Nexus forum disabled. Check ID, KEY, ROLES, STATE, TAG_ID and retention ({ex.GetType().Name}).");
            return null;
        }
    }

    internal void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
            _ = Task.Run(PumpAsync);
    }

    private async Task PumpAsync()
    {
        var failures = 0;
        var gap = false;
        while (true)
        {
            if (_client.ConnectionState != ConnectionState.Connected)
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                continue;
            }
            try
            {
                var cursor = await _delivery.CursorAsync(CancellationToken.None);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
                var page = await _gateway.ForumAsync(_settings, cursor, timeout.Token);
                if (page.Gap && !gap)
                    Console.Error.WriteLine("Nexus forum cursor expired. Check the game archive for missing events.");
                gap = page.Gap;
                foreach (var item in page.Events)
                {
                    if (_client.ConnectionState != ConnectionState.Connected)
                        break;
                    using var attempt = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                    await _delivery.DeliverAsync(item, attempt.Token, page.Gap);
                }
                if (failures != 0)
                    Console.WriteLine("Nexus forum delivery resumed.");
                failures = 0;
                if (!page.More)
                    await Task.Delay(TimeSpan.FromSeconds(3));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failures = Math.Min(failures + 1, 6);
                if (failures is 1 or 5)
                {
                    var reason = ex switch
                    {
                        Discord.Net.HttpException discord => $"Discord HTTP {(int)discord.HttpCode} {discord.DiscordCode}",
                        HttpRequestException http => $"Nexus HTTP {http.StatusCode}",
                        _ => ex.GetType().Name,
                    };
                    Console.Error.WriteLine($"Nexus forum delivery paused ({reason}). Check private forum access, tags, state and feed.");
                }
                await Task.Delay(TimeSpan.FromSeconds(1 << failures));
            }
        }
    }

    internal async Task<NexusForumBinding?> ResolveAsync(SocketMessageComponent component)
    {
        if (component.GuildId != _gateway.Guild || component.ChannelId is not { } thread ||
            component.Message.Author.Id != _client.CurrentUser.Id || component.Message.Source != MessageSource.Bot ||
            component.User.IsBot)
            return null;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var binding = await _delivery.FindAsync(thread, deadline.Token);
        if (binding == null || binding.Thread != thread)
            return null;
        await _transport.VerifyAsync(thread, deadline.Token);
        return binding;
    }
}

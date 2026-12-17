using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Content.DiscordBot;

public sealed class NexusGateway
{
    public ulong Guild { get; }
    private readonly Uri _endpoint;
    private readonly string _secret;
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(15) };

    private NexusGateway(ulong guild, Uri endpoint, string secret)
    {
        Guild = guild;
        _endpoint = endpoint;
        _secret = secret;
    }

    public static bool TryCreate([NotNullWhen(true)] out NexusGateway? gateway)
    {
        var url = Environment.GetEnvironmentVariable("RUCM_NEXUS_API_BASE");
        var secret = Environment.GetEnvironmentVariable("RUCM_NEXUS_API_TOKEN");
        var guild = Environment.GetEnvironmentVariable("RUCM_NEXUS_DISCORD_GUILD");
        return TryCreate(url, secret, guild, out gateway);
    }

    internal static bool TryCreate(string? url, string? secret, string? guild, [NotNullWhen(true)] out NexusGateway? gateway)
    {
        gateway = null;
        url = url?.TrimEnd('/');
        if (!ulong.TryParse(guild, NumberStyles.None, CultureInfo.InvariantCulture, out var guildId) || guildId == 0 ||
            secret is not { Length: >= 32 and <= 200 } || !Uri.TryCreate(url + "/", UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != "https" && !(endpoint.Scheme == "http" && endpoint.IsLoopback)) ||
            endpoint.UserInfo.Length + endpoint.Query.Length + endpoint.Fragment.Length != 0)
            return false;

        gateway = new NexusGateway(guildId, endpoint, secret);
        return true;
    }

    public async Task<(HttpStatusCode Status, string Body)> SendAsync(ulong actor, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post,
            new Uri(_endpoint, "nexus/v1/" + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _secret);
        request.Headers.Add("X-Nexus-Discord-User", actor.ToString(CultureInfo.InvariantCulture));
        if (body != null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            Console.Error.WriteLine($"Nexus gateway {request.Method} route={path.Split('?', 2)[0]} HTTP {(int) response.StatusCode}");
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    // Machine credentials are scoped to this one read route. It never impersonates an administrator.
    internal async Task<NexusForumPage> ForumAsync(NexusForumSettings settings, string? cursor, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_endpoint, NexusForumPage.Path(cursor)));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _secret);
        request.Headers.Add("X-Nexus-Forum-Id", settings.Forum.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add("X-Nexus-Forum-Key", settings.Key);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, cancel);
        return NexusForumPage.Read(await response.Content.ReadAsByteArrayAsync(cancel), cursor);
    }
}

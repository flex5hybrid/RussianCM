using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Content.Server.CMU14.Cmtv;
using Content.Shared.CCVar;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    private void RegisterCmtv()
    {
        _statusHost.AddHandler(async context =>
        {
            var path = context.Url.AbsolutePath;
            if (path is not ("/cmtv/command" or "/cmtv/active_mobs" or "/cmtv/subscribers"))
                return false;

            var token = _config.GetCVar(CCVars.CmtvApiToken);
            if (string.IsNullOrWhiteSpace(token) || !context.RequestHeaders.TryGetValue("Authorization", out var header) ||
                !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes("Bearer " + token), Encoding.UTF8.GetBytes(header.ToString())))
            {
                await context.RespondErrorAsync(HttpStatusCode.Unauthorized);
                return true;
            }
            if (context.RequestMethod != (path == "/cmtv/active_mobs" ? HttpMethod.Get : HttpMethod.Post))
            {
                await context.RespondErrorAsync(HttpStatusCode.MethodNotAllowed);
                return true;
            }
            try
            {
                if (path == "/cmtv/active_mobs")
                {
                    var (status, result) = await RunOnMainThread(() => _entityManager.System<CmtvSystem>().ActiveMobs());
                    await context.RespondJsonAsync(result, status);
                }
                else if (path == "/cmtv/command" && await context.RequestBodyJsonAsync<CmtvCommand>() is { } cmd)
                {
                    var (status, result) = await RunOnMainThread(() => _entityManager.System<CmtvSystem>().Command(cmd));
                    await context.RespondJsonAsync(new { response = result }, status);
                }
                else if (path == "/cmtv/subscribers" && await context.RequestBodyJsonAsync<ulong[]>() is { } ids)
                {
                    await RunOnMainThread(() => _entityManager.System<CmtvSystem>().SetSubscribers(ids));
                    await context.RespondNoContentAsync();
                }
                else
                    await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            }
            catch (JsonException)
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            }
            return true;
        });
    }
}

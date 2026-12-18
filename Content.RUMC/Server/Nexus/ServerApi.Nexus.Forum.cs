using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus;
using Microsoft.Data.Sqlite;
using Robust.Server.ServerStatus;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    private async Task NexusForumEventsAsync(IStatusHandlerContext context, CancellationToken cancel)
    {
        var cursor = System.Web.HttpUtility.ParseQueryString(context.Url.Query)["cursor"];
        if (!string.IsNullOrEmpty(cursor) && (cursor.Length != 32 || !Guid.TryParseExact(cursor, "N", out _)))
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        if (ForumFeed is not {} feed)
        {
            await context.RespondErrorAsync(HttpStatusCode.ServiceUnavailable);
            return;
        }

        NexusForumPage page;
        try
        {
            page = await feed.ReadAsync(cursor, cancel);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or JsonException)
        {
            _sawmill.Warning($"Nexus forum feed unavailable ({ex.GetType().Name}).");
            await context.RespondErrorAsync(HttpStatusCode.ServiceUnavailable);
            return;
        }
        await context.RespondAsync(JsonSerializer.SerializeToUtf8Bytes(page, JsonSerializerOptions.Web),
            HttpStatusCode.OK, "application/json");
    }
}

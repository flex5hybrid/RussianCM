using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration;
using Content.Server.Administration.Systems;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.Players.RateLimiting;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Content.Shared.Players.RateLimiting;
using Robust.Shared.Configuration;
using Robust.Shared.Network;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusPlayerReplyTest
{
    [Test]
    public async Task OfflinePlayerUsesOnlyOwnChannelAndCurrentTicket()
    {
        await using var pair = await PoolManager.GetServerClient(new() { Connected = false, Dirty = true });
        var server = pair.Server;
        var api = server.ResolveDependency<ServerApi>();
        var db = server.ResolveDependency<IServerDbManager>();
        var tickets = server.System<CMUTicketSystem>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var player = new NetUserId(Guid.NewGuid());
        var staff = new NetUserId(Guid.NewGuid());
        var actor = new NexusIdentity(player.UserId, 900002224444UL);
        var code = Guid.NewGuid();
        await db.UpdatePlayerRecordAsync(player, "Player", IPAddress.Loopback, null);
        await db.UpdatePlayerRecordAsync(staff, "Moderator", IPAddress.Loopback, null);
        await db.SetLinkingCode(player.UserId, code);
        await db.LinkDiscordAccountByCode(code, actor.DiscordId);
        await server.WaitPost(() =>
        {
            config.SetCVar(CCVars.AhelpRateLimitPeriod, 600f);
            config.SetCVar(CCVars.AhelpRateLimitCount, 10);
            tickets.Reset();
        });

        var initial = await Snapshot();
        Assert.That(initial.GetProperty("canWrite").GetBoolean(), Is.True);
        Assert.That(initial.GetProperty("ticket").ValueKind, Is.EqualTo(JsonValueKind.Null));
        var open = new ServerApi.NexusPlayerReplyRequest(initial.GetProperty("instance").GetGuid(),
            initial.GetProperty("round").GetInt32(), 0, Guid.NewGuid(), initial.GetProperty("actorKey").GetString()!,
            "0", "[bold]Hello[/bold]");
        Assert.That((await Send(open with { ExpectedActor = api.NexusDutyKey(staff) })).Status, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await Send(open with { Round = open.Round + 1 })).Status, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await Send(open with { Instance = Guid.NewGuid() })).Status, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await Send(open with { Text = "Forged\nline" })).Status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Send(open with { Text = new string('x', 1001) })).Status, Is.EqualTo(HttpStatusCode.BadRequest));
        var forged = JsonSerializer.Serialize(open).TrimEnd('}') + ",\"AdminOnly\":true}";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ServerApi.NexusPlayerReplyRequest>(forged));
        var unlinked = new NexusIdentity(player.UserId, actor.DiscordId + 1);
        Assert.That((await Send(open with { OperationId = Guid.NewGuid() }, sender: unlinked)).Status,
            Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await Snapshot()).GetProperty("ticket").ValueKind, Is.EqualTo(JsonValueKind.Null));

        var opened = await Send(open, duplicate: true);
        Assert.That(opened.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(opened.Opened, Is.True);
        Assert.That(opened.StaffOnline, Is.False);
        Assert.That(await Send(open), Is.EqualTo(opened));
        Assert.That((await Send(open with { Text = "Changed" })).Status, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await Send(open with { OperationId = Guid.NewGuid() })).Status, Is.EqualTo(HttpStatusCode.Conflict));

        await server.WaitAssertion(() =>
        {
            Assert.That(tickets.GetTicket(staff), Is.Null);
            var mine = tickets.GetHistory(player).Single(line => line.TrueSender == player);
            Assert.That(mine.PlayerVisibleText, Is.EqualTo(open.Text));
            Assert.That(mine.AdminOnly, Is.False);
            tickets.RecordMessage(player, staff, "Moderator", "Never show this", true, false, DateTime.Now);
        });
        var current = await Snapshot();
        Assert.That(current.GetRawText(), Does.Not.Contain("Never show this").And.Not.Contain("Moderator"));
        Assert.That(current.GetProperty("total").GetInt32(), Is.EqualTo(1));
        Assert.That(current.GetProperty("ticket").GetProperty("version").GetString(), Is.EqualTo(opened.Version));
        var followUp = open with { Id = opened.Id, OperationId = Guid.NewGuid(), ExpectedVersion = opened.Version!, Text = "Again" };
        var sent = await Send(followUp);
        Assert.That(sent.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(sent.Id, Is.EqualTo(opened.Id));
        Assert.That(sent.Opened, Is.False);
        var pending = followUp with { OperationId = Guid.NewGuid(), ExpectedVersion = sent.Version!, Text = "Too late" };
        var outdated = await Send(pending, interrupt: () =>
            tickets.RecordMessage(player, staff, "Moderator", "Moderator: Done", false, true, DateTime.Now, "Done"));
        Assert.That(outdated.Status, Is.EqualTo(HttpStatusCode.Conflict));
        await server.WaitPost(() => tickets.TryClose(player, staff, "Moderator", "Solved"));
        var closed = await Snapshot();
        Assert.That(closed.GetRawText(), Does.Not.Contain("Moderator").And.Not.Contain("Too late"));
        var next = await Send(followUp with
        {
            OperationId = Guid.NewGuid(), ExpectedVersion = closed.GetProperty("ticket").GetProperty("version").GetString()!,
            Text = "New question",
        });
        Assert.That(next.Opened, Is.True);
        Assert.That(next.Id, Is.GreaterThan(opened.Id));
        var blocked = open with { Id = next.Id, ExpectedVersion = next.Version!, OperationId = Guid.NewGuid() };
        var ban = await db.AddBanAsync(new BanDef(null, BanType.Server, [player], [], [], DateTimeOffset.UtcNow,
            null, [], TimeSpan.Zero, "Private ban details", NoteSeverity.None, staff, null));
        var readOnly = await Snapshot();
        Assert.That(readOnly.GetProperty("canWrite").GetBoolean(), Is.False);
        Assert.That(readOnly.GetProperty("writeBlockedReason").GetString(), Is.EqualTo("server-ban"));
        Assert.That(readOnly.GetRawText(), Does.Not.Contain("Private ban details"));
        Assert.That((await Send(blocked)).Status, Is.EqualTo(HttpStatusCode.Forbidden));
        await db.AddUnbanAsync(new UnbanDef(ban.Id!.Value, staff, DateTimeOffset.UtcNow));
        Assert.That((await Snapshot()).GetProperty("canWrite").GetBoolean(), Is.True);
        await server.WaitPost(() => config.SetCVar(CCVars.AhelpRateLimitCount, 1));
        Assert.That((await Send(blocked with { OperationId = Guid.NewGuid() })).Status, Is.EqualTo(HttpStatusCode.TooManyRequests));
        await server.WaitPost(() => config.SetCVar(CCVars.AhelpRateLimitCount, 0));
        Assert.That((await Snapshot()).GetProperty("writeBlockedReason").GetString(), Is.EqualTo("unavailable"));
        await pair.CleanReturnAsync();

        async Task<JsonElement> Snapshot()
        {
            var task = api.NexusPersonalTicketAsync(player, 0, default);
            await Drive(task);
            return JsonSerializer.SerializeToElement(await task);
        }

        async Task<ServerApi.NexusPlayerReplyResult> Send(ServerApi.NexusPlayerReplyRequest request,
            bool duplicate = false, Action? interrupt = null, NexusIdentity? sender = null)
        {
            Task<ServerApi.NexusPlayerReplyResult> task = null!;
            await server.WaitAssertion(() =>
            {
                task = api.StartNexusPlayerReply(sender ?? actor, request);
                if (duplicate)
                    Assert.That(api.StartNexusPlayerReply(actor, request), Is.SameAs(task));
                interrupt?.Invoke();
            });
            await Drive(task);
            return await task;
        }

        async Task Drive(Task task)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            while (!task.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                await pair.RunTicksSync(1);
            }
            await task;
        }
    }

    [Test]
    public async Task ConnectedAccountSharesGameRateLimit()
    {
        await using var pair = await PoolManager.GetServerClient(new() { Connected = true, Dirty = true });
        await pair.Server.WaitAssertion(() =>
        {
            var server = pair.Server;
            var config = server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(CCVars.AhelpRateLimitCount, 1);
            var rate = server.ResolveDependency<PlayerRateLimitManager>();
            Assert.That(rate.CountAction(pair.Player!, "AdminHelp"), Is.EqualTo(RateLimitStatus.Allowed));
            Assert.That(server.System<BwoinkSystem>().AllowNexusPlayerReply(pair.Player!.UserId,
                server.System<GameTicker>().RoundId), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}

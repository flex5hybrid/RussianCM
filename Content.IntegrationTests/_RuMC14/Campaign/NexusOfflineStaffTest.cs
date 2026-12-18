using System.Net;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration;
using Content.Server.Administration.Notes;
using Content.Server.Administration.Systems;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Server.GameTicking;
using Content.Shared.Database;
using Content.Server.Database;
using Content.Shared.Administration;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusOfflineStaffTest
{
    [Test]
    public async Task OfflineAdminUsesCurrentLinkAndPersistedPermissions()
    {
        await using var pair = await PoolManager.GetServerClient(new() { Connected = false, Dirty = true });
        var server = pair.Server;
        var db = server.ResolveDependency<IServerDbManager>();
        var api = server.ResolveDependency<ServerApi>();
        var user = new NetUserId(Guid.NewGuid());
        var code = Guid.NewGuid();
        const ulong discord = 900001234567UL;
        var actor = new NexusIdentity(user.UserId, discord);

        await db.UpdatePlayerRecordAsync(user, "OfflineAdmin", IPAddress.Loopback, null);
        await db.SetLinkingCode(user.UserId, code);
        await db.LinkDiscordAccountByCode(code, discord);
        Assert.That((await api.FindNexusPlayerAsync("OfflineAdmin", default))?.UserId, Is.EqualTo(user));
        Assert.That((await api.FindNexusPlayerAsync($"<@{discord}>", default))?.UserId, Is.EqualTo(user));
        Assert.That((await api.FindNexusPlayerAsync(user.UserId.ToString(), default))?.UserId, Is.EqualTo(user));
        Assert.That(await api.FindNexusPlayerAsync("AbsentAccount", default), Is.Null);

        Assert.That(await Check(actor, AdminFlags.Adminhelp), Is.Null);
        await CheckMenu();
        var admin = new Admin
        {
            UserId = user.UserId,
            Flags = new()
            {
                new AdminFlag { Flag = AdminFlagsHelper.FlagsToNames(AdminFlags.Adminhelp).Single() },
                new AdminFlag { Flag = AdminFlagsHelper.FlagsToNames(AdminFlags.ViewNotes).Single() },
                new AdminFlag { Flag = AdminFlagsHelper.FlagsToNames(AdminFlags.Logs).Single() },
            },
        };
        await db.AddAdminAsync(admin);
        await CheckMenu("tickets", "profiles");

        var access = await Check(actor, AdminFlags.Adminhelp | AdminFlags.ViewNotes);
        Assert.That(access, Is.Not.Null);
        Assert.That(access!.Session, Is.Null);
        Assert.That(access.Name, Is.EqualTo("OfflineAdmin"));
        Assert.That(access.UserId, Is.EqualTo(user));
        Assert.That(await Check(actor, AdminFlags.Adminhelp | AdminFlags.Ban), Is.Null);
        Assert.That(await Check(new NexusIdentity(user.UserId, discord + 1), AdminFlags.Adminhelp), Is.Null);

        var recipient = new NetUserId(Guid.NewGuid());
        await db.UpdatePlayerRecordAsync(recipient, "TicketPlayer", IPAddress.Loopback, null);
        Assert.That(await api.NexusModerationMenuAsync(access, recipient, default), Is.EqualTo(new ServerApi.NexusModerationMenu(false, false)));
        var notes = server.ResolveDependency<IAdminNotesManager>();
        Task noteWrite = Task.CompletedTask;
        await server.WaitPost(() =>
        {
            noteWrite = notes.AddAdminRemark(access.UserId, access.Name, recipient.UserId, NoteType.Note,
                "Offline moderation test", NoteSeverity.None, true, null);
        });
        await Drive(noteWrite);
        var note = (await db.GetAllAdminRemarks(recipient.UserId)).Single();
        Assert.That(note.CreatedBy?.UserId, Is.EqualTo(user));

        Task<bool> reply = Task.FromResult(false);
        var tickets = server.System<CMUTicketSystem>();
        await server.WaitPost(() =>
        {
            var ticket = tickets.RecordMessage(recipient, recipient, "TicketPlayer", "Request", false, false, DateTime.UtcNow)!;
            var round = server.System<GameTicker>().RoundId;
            reply = server.System<BwoinkSystem>().TrySendNexusReply(access.UserId, access.Name, access.Data,
                access.Session, recipient, round, ticket.Id, "Internal offline reply", staffOnly: true,
                async () => await api.NexusStaffAsync(actor, AdminFlags.Adminhelp) != null);
        });
        await Drive(reply);
        Assert.That(await reply, Is.True);
        await server.WaitAssertion(() =>
        {
            var message = tickets.GetHistory(recipient).Last();
            Assert.That(message.TrueSender, Is.EqualTo(user));
            Assert.That(message.AdminOnly, Is.True);
            Assert.That(message.PlayerVisibleText, Is.Null);
            tickets.Reset();
        });

        Task<bool> delayed = Task.FromResult(true);
        await server.WaitPost(() =>
        {
            var ticket = tickets.RecordMessage(recipient, recipient, "TicketPlayer", "First", false, false, DateTime.UtcNow)!;
            var version = tickets.NexusActivity(ticket).Version;
            var round = server.System<GameTicker>().RoundId;
            delayed = server.System<BwoinkSystem>().TrySendNexusReply(access.UserId, access.Name, access.Data,
                access.Session, recipient, round, ticket.Id, "Outdated", staffOnly: false, () =>
                {
                    tickets.RecordMessage(recipient, recipient, "TicketPlayer", "Another question", false, false, DateTime.UtcNow);
                    return Task.FromResult(true);
                }, version);
        });
        await Drive(delayed);
        Assert.That(await delayed, Is.False);
        await server.WaitAssertion(() =>
        {
            Assert.That(tickets.GetHistory(recipient).Last().Text, Is.EqualTo("Another question"));
            Assert.That(tickets.GetTicket(recipient)!.AnsweredBy, Is.Null);
            tickets.Reset();
        });

        foreach (var flag in new[] { AdminFlags.Admin, AdminFlags.Pii, AdminFlags.EditNotes, AdminFlags.Ban })
            admin.Flags.Add(new AdminFlag { Flag = AdminFlagsHelper.FlagsToNames(flag).Single() });
        await db.UpdateAdminAsync(admin);
        await CheckMenu("tickets", "profiles", "notesWrite", "penalties", "logs", "metrics");
        var editor = (await Check(actor, AdminFlags.Ban | AdminFlags.EditNotes))!;
        Assert.That(await api.NexusModerationMenuAsync(editor, user, default), Is.EqualTo(new ServerApi.NexusModerationMenu(false, false)));
        var targetMenu = api.NexusModerationMenuAsync(editor, recipient, default);
        await Drive(targetMenu);
        Assert.That(await targetMenu, Is.EqualTo(new ServerApi.NexusModerationMenu(true, true)));
        var session = api.NexusSessionAsync(user, default);
        await Drive(session);
        var instance = JsonSerializer.SerializeToElement(await session).GetProperty("instance").GetGuid();
        var issued = DateTimeOffset.UtcNow;
        var ban = await db.AddBanAsync(new BanDef(null, BanType.Server, [recipient], [], [], issued,
            issued.AddHours(1), [], TimeSpan.Zero, "Initial", NoteSeverity.None, user, null));
        var staleBan = new ServerApi.NexusModerationRequest(instance, Guid.NewGuid(), recipient.UserId, "pardon",
            "Stale", true, ban.Id!.Value, null, 0, null, ExpectedVersion: ServerApi.NexusBanVersion(ban));
        await db.EditBan(ban.Id.Value, "Changed", NoteSeverity.None, issued.AddHours(2), user.UserId, issued.AddMinutes(1));
        Task<HttpStatusCode> pardon = null!;
        await server.WaitPost(() => { pardon = api.AcceptModeration(actor, staleBan); });
        await Drive(pardon);
        Assert.That(await pardon, Is.EqualTo(HttpStatusCode.Conflict));
        var unchanged = await db.GetBanAsync(ban.Id.Value);
        Assert.That(unchanged?.Reason, Is.EqualTo("Changed"));
        Assert.That(unchanged!.Unban, Is.Null);

        var expired = await db.AddBanAsync(new BanDef(null, BanType.Server, [recipient], [], [], issued.AddDays(-1),
            issued.AddMinutes(-1), [], TimeSpan.Zero, "Expired", NoteSeverity.None, user, null));
        var saved = (await db.GetBanAsync(expired.Id!.Value))!;
        foreach (var action in new[] { "edit-ban", "pardon" })
        {
            var late = staleBan with
            {
                OperationId = Guid.NewGuid(), Id = expired.Id.Value, Action = action, Minutes = 30,
                ExpectedVersion = ServerApi.NexusBanVersion(saved), ExpectedActor = api.NexusDutyKey(user),
            };
            await server.WaitPost(() => { pardon = api.AcceptModeration(actor, late); });
            await Drive(pardon);
            Assert.That(await pardon, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(ServerApi.NexusBanVersion((await db.GetBanAsync(expired.Id.Value))!),
                Is.EqualTo(ServerApi.NexusBanVersion(saved)));
        }

        Task<ServerApi.NexusTicketResult> transfer = null!;
        var owner = new NetUserId(Guid.NewGuid());
        await server.WaitPost(() =>
        {
            var ticket = tickets.RecordMessage(recipient, recipient, "TicketPlayer", "Hello", false, false, DateTime.UtcNow)!;
            tickets.TryClaim(recipient, owner, "Other");
            var request = new ServerApi.NexusTicketRequest(instance, server.System<GameTicker>().RoundId, ticket.Id,
                recipient.UserId, Guid.NewGuid(), "assign", editor.Name, false, tickets.NexusActivity(ticket).Version);
            transfer = api.StartNexusTicketAction(actor, editor, request);
        });
        await Drive(transfer);
        Assert.That((await transfer).Status, Is.EqualTo(HttpStatusCode.Conflict));
        await server.WaitAssertion(() =>
        {
            Assert.That(tickets.GetTicket(recipient)?.ClaimedBy, Is.EqualTo(owner));
            tickets.Reset();
        });

        await db.AddAdminAsync(new Admin { UserId = recipient.UserId, Flags = new() });
        targetMenu = api.NexusModerationMenuAsync(editor, recipient, default);
        await Drive(targetMenu);
        Assert.That(await targetMenu, Is.EqualTo(new ServerApi.NexusModerationMenu(false, false)));
        editor.Data.Flags |= AdminFlags.Permissions;
        Assert.That(await api.NexusModerationMenuAsync(editor, recipient, default), Is.EqualTo(new ServerApi.NexusModerationMenu(true, true)));
        await db.RemoveAdminAsync(recipient);

        admin.Flags = new()
        {
            new AdminFlag { Flag = AdminFlagsHelper.FlagsToNames(AdminFlags.EditNotes).Single() },
            new AdminFlag { Flag = AdminFlagsHelper.FlagsToNames(AdminFlags.Ban).Single() },
        };
        await db.UpdateAdminAsync(admin);
        await CheckMenu("notesWrite", "penalties");
        var relinked = staleBan with
        {
            OperationId = Guid.NewGuid(), ExpectedVersion = ServerApi.NexusBanVersion(unchanged),
            ExpectedActor = api.NexusDutyKey(recipient),
        };
        await server.WaitPost(() => { pardon = api.AcceptModeration(actor, relinked); });
        await Drive(pardon);
        Assert.That(await pardon, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await db.GetBanAsync(ban.Id.Value))!.Unban, Is.Null);

        admin.Deadminned = true;
        await db.UpdateAdminAsync(admin);
        Assert.That(await Check(actor, AdminFlags.Ban), Is.Null);
        await CheckMenu();

        admin.Deadminned = false;
        admin.Suspended = true;
        await db.UpdateAdminAsync(admin);
        Assert.That(await Check(actor, AdminFlags.Ban), Is.Null);
        await CheckMenu();

        await db.RemoveAdminAsync(user);
        Assert.That(await Check(actor, AdminFlags.Adminhelp), Is.Null);
        await CheckMenu();
        await pair.CleanReturnAsync();

        async Task CheckMenu(params string[] enabled)
        {
            var task = api.NexusSessionAsync(user, default);
            await Drive(task);
            var data = JsonSerializer.SerializeToElement(await task);
            Assert.That(data.GetProperty("instance").GetGuid(), Is.Not.EqualTo(Guid.Empty));
            Assert.That(data.GetProperty("actorKey").GetString(), Is.EqualTo(api.NexusDutyKey(user)));
            Assert.That(data.GetProperty("dutyKey").GetString(),
                Is.EqualTo(enabled.Contains("tickets") ? api.NexusDutyKey(user) : null));
            var menu = data.GetProperty("access").EnumerateObject().ToArray();
            Assert.That(menu, Has.Length.EqualTo(6));
            Assert.That(menu.Where(field => field.Value.GetBoolean()).Select(field => field.Name),
                Is.EquivalentTo(enabled));
        }

        async Task<ServerApi.NexusStaffAccess?> Check(NexusIdentity identity, AdminFlags required)
        {
            var check = api.NexusStaffAsync(identity, required);
            await Drive(check);
            return await check;
        }

        async Task Drive(Task task)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!task.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                await pair.RunTicksSync(1);
            }

            await task;
        }
    }

    [Test]
    public void IndividualDenialOverridesRankPermission()
    {
        var flag = AdminFlagsHelper.FlagsToNames(AdminFlags.Adminhelp).Single();
        var admin = new Admin
        {
            AdminRank = new Content.Server.Database.AdminRank { Name = "Moderator", Flags = new() { new AdminRankFlag { Flag = flag } } },
            Flags = new() { new AdminFlag { Flag = flag, Negative = true } },
        };
        var persisted = Content.Server.Administration.Managers.AdminManager.GetStoredAdminFlags(admin);
        Assert.That(ServerApi.NexusCanUseStoredAdmin(false, false, persisted, AdminFlags.Adminhelp), Is.False);
    }
}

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

        foreach (var flag in new[] { AdminFlags.Admin, AdminFlags.Pii, AdminFlags.EditNotes, AdminFlags.Ban })
            admin.Flags.Add(new AdminFlag { Flag = AdminFlagsHelper.FlagsToNames(flag).Single() });
        await db.UpdateAdminAsync(admin);
        await CheckMenu("tickets", "profiles", "notesWrite", "penalties", "logs", "metrics");

        admin.Deadminned = true;
        await db.UpdateAdminAsync(admin);
        Assert.That(await Check(actor, AdminFlags.Adminhelp), Is.Null);
        await CheckMenu();

        admin.Deadminned = false;
        admin.Suspended = true;
        await db.UpdateAdminAsync(admin);
        Assert.That(await Check(actor, AdminFlags.Adminhelp), Is.Null);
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

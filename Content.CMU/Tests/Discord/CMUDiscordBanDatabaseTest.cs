using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._RuCM.Administration.ModerationRegistry;
using Content.Server._RuCM.Discord;
using Content.Server.Database;
using Content.Shared.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Serialization.Manager;

namespace Content.Tests.CMU14.Discord;

[TestFixture]
public sealed class CMUDiscordBanDatabaseTest : ContentUnitTest
{
    [Test]
    public async Task SqliteSearchAndAccess()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteServerDbContext>().UseSqlite(connection).Options;
        await using var context = new SqliteServerDbContext(options);
        var config = new Mock<IConfigurationManager>();
        config.Setup(c => c.GetCVar(RuMCModerationRegistryCVars.Webhook))
            .Returns("https://discord.com/api/webhooks/1234567890/test_token");
        var db = new ServerDbSqlite(() => options, true, config.Object, true, Mock.Of<ISawmill>(),
            Mock.Of<ISerializationManager>(), false);
        await CheckDatabase(db, context, config);
    }

    private static async Task CheckDatabase(ServerDbBase db, ServerDbContext context, Mock<IConfigurationManager> config)
    {
        var moderator = new NetUserId(Guid.NewGuid());
        var player = new NetUserId(Guid.NewGuid());
        var other = new NetUserId(Guid.NewGuid());
        await db.UpdatePlayerRecord(moderator, "Moderator", IPAddress.Loopback, null);
        await db.UpdatePlayerRecord(player, "Frost_Pilot", IPAddress.Loopback, null);
        await db.UpdatePlayerRecord(other, "OldPilot", IPAddress.Loopback, null);
        const ulong discord = 123456789012345678;
        context.RMCDiscordAccounts.Add(new RMCDiscordAccount { Id = discord });
        context.RMCLinkedAccounts.Add(new RMCLinkedAccount { PlayerId = moderator.UserId, DiscordId = discord });
        var admin = new Admin
        {
            UserId = moderator.UserId,
            AdminRank = new AdminRank { Name = "Moderators", Flags = [new AdminRankFlag { Flag = "BAN" }] },
            Flags = [],
        };
        context.Admin.Add(admin);
        context.Preference.Add(new Preference
        {
            UserId = player.UserId, AdminOOCColor = "#ffffff",
            Profiles = { Slot(0, "Other Name"), Slot(1, "Анна Орлова"), Slot(2, "Анна Ветрова") },
        });
        context.Preference.Add(new Preference
        {
            UserId = other.UserId, AdminOOCColor = "#ffffff", Profiles = { Slot(0, "Анна Орлова") },
        });
        await context.SaveChangesAsync();

        var linked = new CMUBanModerator(moderator.UserId, "Moderator");
        Assert.That(await db.GetCMUBanModerator(discord), Is.EqualTo(linked));
        Assert.That(await db.GetCMUBanModerator(discord + 1), Is.Null);
        admin.Flags.Add(new AdminFlag { Flag = "BAN", Negative = true });
        await context.SaveChangesAsync();
        Assert.That(await db.GetCMUBanModerator(discord), Is.Null);
        admin.Flags.Single().Negative = false;
        admin.AdminRank = null;
        await context.SaveChangesAsync();
        Assert.That(await db.GetCMUBanModerator(discord), Is.EqualTo(linked));
        admin.Suspended = true;
        await context.SaveChangesAsync();
        Assert.That(await db.GetCMUBanModerator(discord), Is.Null);
        admin.Suspended = false;
        admin.Deadminned = true;
        await context.SaveChangesAsync();
        Assert.That(await db.GetCMUBanModerator(discord), Is.Null);

        admin.Deadminned = false;
        await context.SaveChangesAsync();
        Assert.That(await db.FindCMUBanPlayers("pilot", false), Is.Empty);
        Assert.That(await db.FindCMUBanPlayers("%_", true), Is.Empty);
        Assert.That((await db.FindCMUBanPlayers("frost_pilot", false)).Single().Id, Is.EqualTo(player.UserId));
        Assert.That((await db.FindCMUBanPlayers("вЕтр", true)).Single().Character, Is.EqualTo("Анна Ветрова"));
        Assert.That((await db.FindCMUBanPlayers("анна", true)).Select(p => p.Id),
            Is.EquivalentTo(new[] { player.UserId, other.UserId }));
        Assert.That((await db.GetCMUBanHistory(player.UserId, 0))!.Entries, Is.Empty);

        var now = DateTime.UtcNow;
        var lifted = await db.AddBanAsync(new BanDef(null, BanType.Server, [player], [], [],
            now, null, [], TimeSpan.Zero, "lifted", NoteSeverity.High, moderator, null));
        await db.AddUnbanAsync(new UnbanDef(lifted.Id!.Value, moderator, now));
        await db.AddBanAsync(new BanDef(null, BanType.Server, [player], [], [],
            now.AddDays(-2), now.AddDays(-1), [], TimeSpan.Zero, "expired", NoteSeverity.High, moderator, null));
        await db.AddBanAsync(new BanDef(null, BanType.Role, [player], [], [],
            now.AddDays(-4), null, [], TimeSpan.Zero, "role", NoteSeverity.High, moderator, null,
            roles: [new("Job", "Marine")]));
        await db.AddChatBan(null, player, null, null, null, ChatType.Ooc, moderator, "chat");
        Assert.That((await db.FindCMUBanPlayers("Frost_Pilot", false)).Single().AlreadyBanned, Is.False);
        var saved = await db.AddBanAsync(new BanDef(null, BanType.Server, [player], [], [],
            now.AddDays(-3), null, [], TimeSpan.Zero, "active", NoteSeverity.High, moderator, null)
            { CMUAdminNickname = "МодЛис" });
        Assert.That((await db.GetBanAsync(saved.Id!.Value))!.CMUAdminNickname, Is.EqualTo("МодЛис"));
        var records = (await context.Set<RuMCModerationOutbox>().AsNoTracking().ToArrayAsync())
            .Select(r => JsonSerializer.Deserialize<RuMCModerationRecord>(r.Payload)!).ToArray();
        var unsigned = records.Single(r => r.Reason == "lifted");
        Assert.That(unsigned.Admin, Is.EqualTo(linked.Id));
        Assert.That(unsigned.AdminNickname, Is.Null);
        var queued = records.Single(r => r.AdminNickname == "МодЛис");
        Assert.That(queued.Admin, Is.EqualTo(moderator.UserId));
        Assert.That(queued.Reason, Is.EqualTo("active"));
        Assert.That((await db.FindCMUBanPlayers("Frost_Pilot", false)).Single().AlreadyBanned, Is.True);

        var first = (await db.GetCMUBanHistory(player.UserId, 0))!;
        Assert.That(first.More, Is.True);
        Assert.That(first.Entries.Select(e => e.Reason), Is.EqualTo(new[] { "chat", "active", "role", "lifted" }));
        Assert.That(first.Entries.Select(e => e.Admin), Is.All.EqualTo("Moderator"));
        Assert.That(first.Entries[1].AdminNickname, Is.EqualTo("МодЛис"));
        Assert.That(first.Entries[3].AdminNickname, Is.Null);
        Assert.That(first.Entries[2].Scope, Is.EqualTo("Marine"));
        Assert.That(first.Entries[3].Lifted, Is.Not.Null);
        var last = (await db.GetCMUBanHistory(player.UserId, 1))!;
        Assert.That(last.More, Is.False);
        Assert.That(last.Entries.Single().Reason, Is.EqualTo("expired"));
        Assert.That((await db.GetCMUBanHistory(other.UserId, 0))!.Entries, Is.Empty);

        CMUPardonRequest Lift(CMUBanEntry entry) =>
            new(player.UserId, entry, moderator.UserId, "Лиса", "Апелляция одобрена");
        var chat = Lift(first.Entries[0]);
        var server = Lift(first.Entries[1]);
        var role = Lift(first.Entries[2]);
        var version = db.ModerationQueueVersion;
        foreach (var invalid in new[]
                 {
                     Lift(last.Entries.Single()), Lift(first.Entries[3]), chat with { Player = other.UserId },
                     server with { Admin = player.UserId }, server with { Player = other.UserId },
                     Lift(server.Ban with { Type = BanType.Role }), Lift(server.Ban with { Reason = "changed" }),
                     Lift(role.Ban with { Scope = "different" }), Lift(chat.Ban with { Scope = "Dead" }),
                 })
            Assert.That(await db.TryCMUPardonAsync(invalid), Is.EqualTo(CMUPardonResult.Stale));

        if (context.Database.IsSqlite())
        {
            await context.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER fail_queue BEFORE INSERT ON rumc_moderation_outbox BEGIN SELECT RAISE(ABORT, 'outbox'); END;");
            Assert.ThrowsAsync<DbUpdateException>(() => db.TryCMUPardonAsync(server));
            Assert.ThrowsAsync<DbUpdateException>(() => db.TryCMUPardonAsync(chat));
            await context.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_queue;");
            Assert.That((await db.GetBanAsync(saved.Id.Value))!.Unban, Is.Null);
            Assert.That(await db.GetActiveChatBans(player.UserId), Has.Count.EqualTo(1));
        }

        Assert.That(db.ModerationQueueVersion, Is.EqualTo(version));
        foreach (var valid in new[] { server, role, chat })
        {
            Assert.That(await db.TryCMUPardonAsync(valid), Is.EqualTo(CMUPardonResult.Queued));
            Assert.That(await db.TryCMUPardonAsync(valid), Is.EqualTo(CMUPardonResult.Stale));
        }

        Assert.That(db.ModerationQueueVersion, Is.EqualTo(version + 3));
        Assert.That((await db.GetBanAsync(saved.Id.Value))!.Unban!.UnbanningAdmin, Is.EqualTo(moderator));
        Assert.That(await db.GetActiveChatBans(player.UserId), Is.Empty);
        Assert.That((await db.FindCMUBanPlayers("Frost_Pilot", false)).Single().AlreadyBanned, Is.False);
        var pardons = (await context.Set<RuMCModerationOutbox>().AsNoTracking().ToArrayAsync())
            .Select(r => JsonSerializer.Deserialize<RuMCModerationRecord>(r.Payload)!)
            .Where(r => r.PardonedBanId != null).ToArray();
        Assert.That(pardons, Has.Length.EqualTo(3));
        Assert.That(pardons.All(r => r.AdminNickname == "Лиса" && r.Reason == server.Reason
            && r.Admin == moderator.UserId && r.Players.Single() == player.UserId), Is.True);
        Assert.That(pardons.Single(r => r.Kind == RuMCModerationKind.ServerBan).PardonedBanId, Is.EqualTo(server.Ban.Id));
        Assert.That(pardons.Single(r => r.Kind == RuMCModerationKind.RoleBan).Scope, Is.EqualTo("Marine"));
        Assert.That(pardons.Single(r => r.Kind == RuMCModerationKind.ChatBan).ChatChannels, Is.EqualTo(ChatType.Ooc));
        var history = (await db.GetCMUBanHistory(player.UserId, 0))!.Entries
            .Concat((await db.GetCMUBanHistory(player.UserId, 1))!.Entries).ToArray();
        Assert.That(history.Count(e => e.Lifted != null && e.LiftReason == server.Reason
            && e.LiftNickname == "Лиса" && e.LiftedBy == "Moderator"), Is.EqualTo(3));
        Assert.That(history.Single(e => e.Reason == "active").AdminNickname, Is.EqualTo("МодЛис"));

        config.Setup(c => c.GetCVar(RuMCModerationRegistryCVars.Webhook)).Returns("");
        await db.AddBanAsync(new BanDef(null, BanType.Server, [player, other], [], [],
            now, null, [], TimeSpan.Zero, "shared", NoteSeverity.High, moderator, null));
        var shared = (await db.GetCMUBanHistory(player.UserId, 0))!.Entries.First();
        Assert.That(shared.PlayerCount, Is.EqualTo(2));
        Assert.That(await db.TryCMUPardonAsync(Lift(shared) with { Admin = other.UserId }), Is.EqualTo(CMUPardonResult.Stale));
        Assert.That(await db.TryCMUPardonAsync(Lift(shared)), Is.EqualTo(CMUPardonResult.RegistryDisabled));
        Assert.That(db.ModerationQueueVersion, Is.EqualTo(version + 3));
        Assert.That((await db.GetCMUBanHistory(other.UserId, 0))!.Entries.Single().Lifted, Is.Not.Null);
    }

    private static Profile Slot(int slot, string name) => new()
    {
        Slot = slot, CharacterName = name, Age = 25, Sex = "Female", Gender = "Female", Species = "Human",
        ArmorPreference = "", FlavorText = "", HairName = "", HairColor = "#000000", FacialHairName = "",
        FacialHairColor = "#000000", EyeColor = "#000000", SkinColor = "#000000",
    };
}

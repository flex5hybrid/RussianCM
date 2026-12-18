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
        await CheckDatabase(db, context);
    }

    private static async Task CheckDatabase(ServerDbBase db, ServerDbContext context)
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

        Assert.That(await db.GetCMUBanModerator(discord), Is.EqualTo(moderator.UserId));
        Assert.That(await db.GetCMUBanModerator(discord + 1), Is.Null);
        admin.Flags.Add(new AdminFlag { Flag = "BAN", Negative = true });
        await context.SaveChangesAsync();
        Assert.That(await db.GetCMUBanModerator(discord), Is.Null);
        admin.Flags.Single().Negative = false;
        admin.AdminRank = null;
        await context.SaveChangesAsync();
        Assert.That(await db.GetCMUBanModerator(discord), Is.EqualTo(moderator.UserId));
        admin.Suspended = true;
        await context.SaveChangesAsync();
        Assert.That(await db.GetCMUBanModerator(discord), Is.Null);
        admin.Suspended = false;
        admin.Deadminned = true;
        await context.SaveChangesAsync();
        Assert.That(await db.GetCMUBanModerator(discord), Is.Null);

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
        var queued = (await context.Set<RuMCModerationOutbox>().AsNoTracking().ToArrayAsync())
            .Select(r => JsonSerializer.Deserialize<RuMCModerationRecord>(r.Payload)!)
            .Single(r => r.AdminNickname == "МодЛис");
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
    }

    private static Profile Slot(int slot, string name) => new()
    {
        Slot = slot, CharacterName = name, Age = 25, Sex = "Female", Gender = "Female", Species = "Human",
        ArmorPreference = "", FlavorText = "", HairName = "", HairColor = "#000000", FacialHairName = "",
        FacialHairColor = "#000000", EyeColor = "#000000", SkinColor = "#000000",
    };
}

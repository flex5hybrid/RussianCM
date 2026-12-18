using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RMC14.Admin;
using Content.Server._RuCM.Discord;
using Content.Server._RuCM.Administration.ModerationRegistry;
using Content.Server.Administration.Managers;
using Content.Server.CMU14.Discord.Bans;
using Content.Server.Database;
using Content.Shared._RMC14.Admin.ChatBans;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Content.Shared.Players;
using Discord;
using Moq;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Tests.CMU14.Discord;

[TestFixture]
public sealed class CMUDiscordBansTest : ContentUnitTest
{
    [Test]
    public void OnlyRequestedChannel()
    {
        const ulong guild = 1374886206579408927;
        const ulong channel = 1583270926458552512;
        Assert.That(CMUDiscordBans.InChannel(guild, channel), Is.True);
        Assert.That(CMUDiscordBans.InChannel(guild + 1, channel), Is.False);
        Assert.That(CMUDiscordBans.InChannel(guild, channel + 1), Is.False);
        Assert.That(CMUDiscordBans.InChannel(null, channel), Is.False);
    }

    [TestCase("0", 0)]
    [TestCase("навсегда", 0)]
    [TestCase("30", 30)]
    [TestCase("12Ч", 720)]
    [TestCase("7d", 10080)]
    [TestCase("2 д", 2880)]
    [TestCase("30м", 30)]
    [TestCase("perm", 0)]
    [TestCase("", -1)]
    [TestCase("0d", -1)]
    [TestCase("-1", -1)]
    [TestCase("1.5h", -1)]
    [TestCase("999999999d", -1)]
    public void ParsesExplicitDuration(string text, int expected)
    {
        var valid = CMUDiscordBans.TryMinutes(text, out var minutes);
        Assert.That(valid ? minutes : -1, Is.EqualTo(expected));
    }

    [TestCase("ru-RU", "Игровые блокировки", "Снят", "Истёк")]
    [TestCase("en-US", "Game bans", "Lifted", "Expired")]
    public void BuildsLocalizedDiscordComponents(string language, string title, string lifted, string expired)
    {
        var cards = LoadCards(language);
        var panel = cards.Panel();
        Assert.That(panel.Embed.Title, Is.EqualTo(title));
        var buttons = Buttons(panel);
        Assert.That(buttons.Length, Is.EqualTo(3));
        foreach (var button in buttons)
            Assert.That(cards.Form(button.CustomId).CustomId, Is.EqualTo(button.CustomId));
        var inputs = cards.Form(CMUBanCards.Issue).Component.Components.OfType<ActionRowComponent>()
            .SelectMany(row => row.Components).OfType<TextInputComponent>().ToDictionary(field => field.CustomId);
        Assert.That(inputs.Keys, Is.EquivalentTo(new[] { "query", "duration", "reason" }));
        Assert.That(inputs.Values.All(f => f.Required == true), Is.True);
        Assert.That(inputs["duration"].Label, Does.Contain(language == "ru-RU" ? "12ч" : "12h").And.Contain("0"));
        Assert.That(panel.Embed.Description, Does.Contain(language == "ru-RU" ? "7д" : "7d"));

        var now = DateTime.UtcNow;
        var id = Guid.NewGuid();
        var reason = "**text** @everyone " + new string('x', 4000);
        var page = new CMUBanPage("Pilot", [
            new(1, BanType.Server, "Admin", now, null, now, reason, "", "ModLynx", "Appeal", "ModFox", "Lifter"),
            new(2, BanType.Role, null, now, now.AddMinutes(-1), null, reason, "Marine"),
            new(3, null, null, now, null, null, reason, "Ooc"),
        ], true);
        var history = cards.History(id, 0, page);
        Assert.That(history.Embed.Fields[0].Name, Does.Contain(lifted));
        Assert.That(history.Embed.Fields[0].Value, Does.Contain("Admin").And.Contain("ModLynx"));
        Assert.That(history.Embed.Fields[0].Value, Does.Contain("Appeal").And.Contain("ModFox").And.Contain("Lifter"));
        Assert.That(history.Embed.Fields[1].Name, Does.Contain(expired));
        Assert.That(history.Embed.Fields[2].Value, Does.Contain("Ooc"));
        Assert.That(history.Embed.Fields.All(f => f.Value.Length <= 1024 && !f.Value.Contains("**text**")), Is.True);
        Assert.That(Buttons(history).Last().CustomId, Is.EqualTo($"cmu-ban:page:{id:N}:1"));
        var lift = Buttons(history).Single(b => b.CustomId.Contains(":lift:"));
        Assert.That(CMULiftTarget.TryParse(lift.CustomId, out var selected), Is.True);
        Assert.That(selected, Is.EqualTo(new CMULiftTarget(id, null, 3, 0)));
        var form = cards.LiftForm()(selected);
        Assert.That(form.CustomId, Is.EqualTo(lift.CustomId));
        var fields = form.Component.Components.OfType<ActionRowComponent>()
            .SelectMany(row => row.Components).OfType<TextInputComponent>().ToArray();
        Assert.That(fields.Select(f => f.CustomId), Is.EquivalentTo(new[] { "admin_nickname", "reason" }));
        Assert.That(fields.All(f => f.Required == true), Is.True);
        var longName = new string('_', 80);
        var longEntry = new CMUBanEntry(99, BanType.Role, longName, now, null, now, reason, reason,
            longName, reason, longName, longName);
        var full = cards.History(id, 1, new CMUBanPage(longName, Enumerable.Repeat(longEntry, 4).ToArray(), true));
        Assert.That(full.Embed.Fields.All(f => f.Value.Length <= 1024), Is.True);
        var many = Enumerable.Range(0, 11)
            .Select(i => new CMUBanPlayer(Guid.NewGuid(), $"Pilot{i}", "Marine", now, false)).ToArray();
        Assert.That(Buttons(cards.Matches(many)), Has.Length.EqualTo(10));
    }

    [Test]
    public async Task ReconnectOnlyUpdatesThisBotsBanPanel()
    {
        var cards = LoadCards("ru-RU");
        var panel = cards.Panel();
        var link = new ComponentBuilder().WithButton("Link", DiscordLinkPanel.Component).Build();
        Mock<IUserMessage> Message(ulong author, MessageComponent buttons)
        {
            var message = new Mock<IUserMessage>();
            message.SetupGet(m => m.Author.Id).Returns(author);
            message.SetupGet(m => m.Components).Returns(buttons.Components);
            return message;
        }
        var other = Message(10, panel.Buttons!);
        var linking = Message(42, link);
        var own = Message(42, panel.Buttons!);
        async IAsyncEnumerable<IReadOnlyCollection<IMessage>> History()
        {
            await Task.Yield();
            yield return new[] { other.Object, linking.Object };
            yield return new[] { own.Object };
        }
        var channel = new Mock<IMessageChannel>(MockBehavior.Strict);
        var options = new RequestOptions();
        channel.Setup(c => c.GetMessagesAsync(int.MaxValue, CacheMode.AllowDownload, options)).Returns(History());
        var result = await DiscordLinkPanel.PublishPanel(channel.Object, 42, CMUBanCards.Issue,
            null, panel.Embed, panel.Buttons!, options);
        Assert.That(result, Is.SameAs(own.Object));
        own.Verify(m => m.ModifyAsync(It.IsAny<Action<MessageProperties>>(), options), Times.Once);
    }

    [Test]
    public void RegistryShowsVerifiedIssuerAndPreservesLegacyAndPardonSignatures()
    {
        LoadCards("ru-RU");
        var admin = Guid.NewGuid();
        var accounts = new Dictionary<Guid, RuMCModerationAccount> { [admin] = new("RealAccount", null) };
        var record = new RuMCModerationRecord(RuMCModerationKind.ServerBan, [], admin, "Reason",
            DateTime.UtcNow, null, []);
        var card = RuMCModerationEmbed.Build(record, Guid.NewGuid(), accounts, "RuCM",
            IoCManager.Resolve<ILocalizationManager>()).Embeds!.Single();
        Assert.That(card.Fields.Single(f => f.Name == "Выдал").Value, Does.Contain("RealAccount"));
        Assert.That(card.Fields.Any(f => f.Name == "Ник администратора"), Is.False);

        var legacy = RuMCModerationEmbed.Build(record with { AdminNickname = "Мод_Лис" }, Guid.NewGuid(), accounts,
            "RuCM", IoCManager.Resolve<ILocalizationManager>()).Embeds!.Single();
        Assert.That(legacy.Fields.Single(f => f.Name == "Выдал").Value, Does.Contain("RealAccount"));
        Assert.That(legacy.Fields.Single(f => f.Name == "Ник администратора").Value, Is.EqualTo(@"Мод\_Лис"));

        var lift = RuMCModerationEmbed.Build(record with { PardonedBanId = 42, Reason = "Апелляция", AdminNickname = "Мод_Лис" },
            Guid.NewGuid(), accounts, "RuCM", IoCManager.Resolve<ILocalizationManager>()).Embeds!.Single();
        Assert.That(lift.Title, Does.Contain("Бан снят").And.Contain("#42"));
        Assert.That(lift.Description, Does.Contain("Причина разбана").And.Contain("Апелляция"));
        Assert.That(lift.Fields.Single(f => f.Name == "Снял").Value, Does.Contain("RealAccount"));
        Assert.That(lift.Fields.Single(f => f.Name == "Ник администратора").Value, Is.EqualTo(@"Мод\_Лис"));
        Assert.That(lift.Fields.Any(f => f.Name == "Действует до" || f.Name == "Выдал"), Is.False);
    }

    [Test]
    public async Task PardonFromHistoryBindsBanTypeAndChecksPermissionsAgain()
    {
        var cards = LoadCards("ru-RU");
        var db = new Mock<IServerDbManager>();
        var bans = new Mock<IBanManager>();
        var admin = new CMUBanModerator(Guid.NewGuid(), "Moderator");
        var player = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var server = new CMUBanEntry(8, BanType.Server, "Admin", now, null, null, "Server", "", PlayerCount: 2);
        var chat = new CMUBanEntry(8, null, "Admin", now, null, null, "Spam", "Ooc");
        var page = new CMUBanPage("Pilot", [server, chat], false);
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(admin);
        db.Setup(d => d.GetCMUBanModerator(2)).ReturnsAsync(new CMUBanModerator(Guid.NewGuid(), "Other"));
        db.Setup(d => d.GetCMUBanHistory(player, 1)).ReturnsAsync(page);
        var actions = new CMUDiscordBans(db.Object, bans.Object, cards, CancellationToken.None);
        var history = await actions.Execute(1, $"cmu-ban:page:{player:N}:1");
        var buttons = Buttons(history).Where(b => b.CustomId.Contains(":lift:")).ToArray();
        Assert.That(buttons, Has.Length.EqualTo(2));
        var shared = await actions.Execute(1, buttons[0].CustomId, reason: "OK", adminNickname: "Fox");
        Assert.That(shared.Embed.Fields.Last().Value, Does.Contain("2"));
        var action = buttons[1].CustomId;
        var badReason = await actions.Execute(1, action, reason: "   ", adminNickname: "Fox");
        var badSignature = await actions.Execute(1, action, reason: "OK", adminNickname: "  ");
        Assert.That(badReason.Buttons, Is.Null);
        Assert.That(badSignature.Buttons, Is.Null);

        Task<CMUBanCard> Preview() => actions.Execute(1, action, reason: " Appeal ", adminNickname: " Fox ");
        var preview = await Preview();
        Assert.That(preview.Embed.Description, Does.Contain("Spam").And.Contain("Ooc"));
        var confirm = Buttons(preview).First().CustomId;
        await actions.Execute(2, confirm);
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync((CMUBanModerator?) null);
        await actions.Execute(1, confirm);
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(admin);
        await actions.Execute(1, Buttons(preview).Last().CustomId);
        await actions.Execute(1, confirm);
        bans.Verify(b => b.TryCMUPardonAsync(It.IsAny<CMUPardonRequest>()), Times.Never);

        var request = new CMUPardonRequest(player, chat, admin.Id, "Fox", "Appeal");
        bans.Setup(b => b.TryCMUPardonAsync(request)).ReturnsAsync(CMUPardonResult.Queued);
        confirm = Buttons(await Preview()).First().CustomId;
        var result = await actions.Execute(1, confirm);
        Assert.That(result.Embed.Title, Is.EqualTo("Бан снят"));
        Assert.That(result.Embed.Footer!.Value.Text, Does.Contain("очередь"));
        Assert.That(Buttons(result).Single().CustomId, Is.EqualTo($"cmu-ban:page:{player:N}:0"));
        await actions.Execute(1, confirm);
        db.Setup(d => d.GetCMUBanHistory(player, 1)).ReturnsAsync(page with { Entries = [server, chat with { Lifted = now }] });
        Assert.That(Buttons(await Preview()).Single().CustomId, Does.Contain(":page:"));
        bans.Verify(b => b.TryCMUPardonAsync(request), Times.Once);
        bans.Verify(b => b.CreateServerBanAsync(It.IsAny<CreateServerBanInfo>()), Times.Never);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("Test\nAdmin")]
    [TestCase("Test\u202eAdmin")]
    [TestCase("<@123>")]
    [TestCase("@everyone")]
    [TestCase("123456789012345678901234567890123")]
    public async Task PardonRejectsInvalidSignature(string nickname)
    {
        var cards = LoadCards("ru-RU");
        var db = new Mock<IServerDbManager>();
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(new CMUBanModerator(Guid.NewGuid(), "Moderator"));
        var actions = new CMUDiscordBans(db.Object, Mock.Of<IBanManager>(), cards, CancellationToken.None);
        var action = new CMULiftTarget(Guid.NewGuid(), BanType.Server, 7, 0).CustomId;
        var response = await actions.Execute(1, action, reason: "Test", adminNickname: nickname);
        Assert.That(response.Buttons, Is.Null);
        Assert.That(response.Embed.Description, Does.Contain("ник администратора"));
    }

    [Test]
    public async Task RechecksAuthorityConsumesOnceAndAwaitsTheGameBan()
    {
        var cards = LoadCards("ru-RU");
        var admin = new CMUBanModerator(Guid.NewGuid(), "ModLynx");
        var target = new CMUBanPlayer(Guid.NewGuid(), "Pilot", null, DateTime.UtcNow, false);
        var db = new Mock<IServerDbManager>();
        var bans = new Mock<IBanManager>(MockBehavior.Strict);
        db.Setup(d => d.FindCMUBanPlayers("Pilot", false)).ReturnsAsync([target]);
        var actions = new CMUDiscordBans(db.Object, bans.Object, cards, CancellationToken.None);

        await actions.Execute(1, CMUBanCards.Ckey, "Pilot");
        db.Verify(d => d.FindCMUBanPlayers(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(admin);
        db.Setup(d => d.GetCMUBanModerator(2)).ReturnsAsync(new CMUBanModerator(Guid.NewGuid(), "Other"));
        var preview = await actions.Execute(1, CMUBanCards.Issue, "Pilot", "2ч", "Test");
        Assert.That(preview.Embed.Fields.Single(f => f.Name == "От имени").Value, Is.EqualTo(admin.Ckey));
        var confirm = Buttons(preview).First().CustomId;
        await actions.Execute(2, confirm);
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync((CMUBanModerator?) null);
        await actions.Execute(1, confirm);
        // A newly linked admin with an identical display name cannot confirm the old draft.
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(admin with { Id = Guid.NewGuid() });
        await actions.Execute(1, confirm);
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(admin);
        await actions.Execute(1, Buttons(preview).Last().CustomId);
        await actions.Execute(1, confirm);
        bans.Verify(b => b.CreateServerBanAsync(It.IsAny<CreateServerBanInfo>()), Times.Never);

        var saved = new TaskCompletionSource<BanDef>();
        bans.Setup(b => b.CreateServerBanAsync(It.IsAny<CreateServerBanInfo>())).Returns(saved.Task);
        preview = await actions.Execute(1, CMUBanCards.Issue, "Pilot", "2ч", "Test", "ForgedName");
        Assert.That(preview.Embed.Fields.Single(f => f.Name == "От имени").Value, Is.EqualTo(admin.Ckey));
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(admin with { Ckey = "RenamedMod" });
        confirm = Buttons(preview).First().CustomId;
        var issuing = actions.Execute(1, confirm);
        Assert.That(issuing.IsCompleted, Is.False);
        await actions.Execute(1, confirm);
        bans.Verify(b => b.CreateServerBanAsync(It.IsAny<CreateServerBanInfo>()), Times.Once);
        var now = DateTime.UtcNow;
        saved.SetResult(new BanDef(42, BanType.Server, [new NetUserId(target.Id)], [], [],
            now, now.AddHours(2), [], TimeSpan.Zero, "Test", NoteSeverity.High, new NetUserId(admin.Id), null));
        var result = (await issuing).Embed;
        Assert.That(result.Footer!.Value.Text, Does.Contain("#42"));
        Assert.That(result.Fields.Single(f => f.Name == "Выдал").Value, Is.EqualTo("RenamedMod"));
        Assert.That(result.Fields.Any(f => f.Name == "Ник администратора"), Is.False);
    }

    [Test]
    public async Task OnlineRestrictionsChangeOnlyAfterTheSelectedPardonCommits()
    {
        var db = new Mock<IServerDbManager>();
        var network = new Mock<INetManager>();
        var manager = new BanManager();
        var chats = new RMCChatBansManager();
        var player = new NetUserId(Guid.NewGuid());
        var session = new Mock<ICommonSession>();
        session.SetupGet(s => s.Status).Returns(SessionStatus.InGame);
        session.SetupGet(s => s.Channel).Returns(Mock.Of<INetChannel>());
        var offline = new Mock<ICommonSession>();
        offline.SetupGet(s => s.Status).Returns(SessionStatus.Disconnected);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Set(string name, object value) => typeof(BanManager).GetField(name, flags)!.SetValue(manager, value);
        Set("_db", db.Object);
        Set("_cmuChatBans", chats);
        Set("_netManager", network.Object);
        Set("_sawmill", Mock.Of<ISawmill>());
        var roles = (Dictionary<ICommonSession, List<BanDef>>) typeof(BanManager)
            .GetField("_cachedRoleBans", flags)!.GetValue(manager)!;
        var bans = (Dictionary<NetUserId, List<ChatBan>>) typeof(RMCChatBansManager)
            .GetField("_bans", flags)!.GetValue(chats)!;
        var now = DateTime.UtcNow;
        var role = new BanDef(7, BanType.Role, [player], [], [], now, null, [], TimeSpan.Zero,
            "role", NoteSeverity.High, null, null, roles: [new("Job", "Marine")]);
        roles[session.Object] = [role];
        roles[offline.Object] = [role];
        bans[player] = [new(7, ChatType.Ooc, now, null, null, null, "spam"),
            new(8, ChatType.Looc, now, null, null, null, "other")];
        var chatRequest = new CMUPardonRequest(player.UserId, new(7, null, null, now, null, null, "spam", "Ooc"),
            Guid.NewGuid(), "Fox", "Appeal");
        var roleRequest = chatRequest with { Ban = new(7, BanType.Role, null, now, null, null, "role", "Marine") };
        db.SetupSequence(d => d.TryCMUPardonAsync(chatRequest))
            .ReturnsAsync(CMUPardonResult.Stale).ReturnsAsync(CMUPardonResult.Queued);
        db.Setup(d => d.TryCMUPardonAsync(roleRequest)).ReturnsAsync(CMUPardonResult.Queued);
        await manager.TryCMUPardonAsync(chatRequest);
        Assert.That(chats.IsChatBanned(player, ChatType.Ooc), Is.True);
        await manager.TryCMUPardonAsync(chatRequest);
        Assert.That(chats.IsChatBanned(player, ChatType.Ooc), Is.False);
        Assert.That(chats.IsChatBanned(player, ChatType.Looc), Is.True);
        Assert.That(roles[session.Object], Has.Count.EqualTo(1));
        await manager.TryCMUPardonAsync(roleRequest);
        Assert.That(roles[session.Object], Is.Empty);
        network.Verify(n => n.ServerSendMessage(It.Is<MsgRoleBans>(m => m.JobBans.Count == 0),
            session.Object.Channel), Times.Once);
        network.VerifyNoOtherCalls();
    }

    [Test]
    public async Task GameManagerBuildsAccountOnlyBanAndPropagatesFailedWrite()
    {
        var db = new Mock<IServerDbManager>();
        var config = new Mock<IConfigurationManager>();
        config.Setup(c => c.GetCVar(CCVars.ServerBanDefaultSeverity)).Returns("High");
        var admin = new CMUBanModerator(Guid.NewGuid(), "RealAdmin");
        var target = new CMUBanPlayer(Guid.NewGuid(), "Pilot", null, DateTime.UtcNow, false);
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(admin);
        db.Setup(d => d.FindCMUBanPlayers("Pilot", false)).ReturnsAsync([target]);
        db.Setup(d => d.GetPlayTimes(target.Id, default)).ReturnsAsync([]);
        BanDef? write = null;
        db.Setup(d => d.AddBanAsync(It.IsAny<BanDef>()))
            .Callback<BanDef>(b => write = b).ThrowsAsync(new IOException("Failed insert"));
        var manager = new BanManager();
        void Set(string name, object value) => typeof(BanManager)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, value);
        Set("_db", db.Object);
        Set("_cfg", config.Object);
        Set("_systems", Mock.Of<IEntitySystemManager>());
        var actions = new CMUDiscordBans(db.Object, manager, LoadCards("ru-RU"), CancellationToken.None);
        var preview = await actions.Execute(1, CMUBanCards.Issue, "Pilot", "2ч", "Test", "ForgedName");
        var confirm = Buttons(preview).First().CustomId;
        Assert.ThrowsAsync<IOException>(() => actions.Execute(1, confirm));
        Assert.That(write!.BanningAdmin, Is.EqualTo(new NetUserId(admin.Id)));
        Assert.That(write.CMUAdminNickname, Is.Null);
        Assert.That(write.UserIds.Single(), Is.EqualTo(new NetUserId(target.Id)));
        Assert.That(write.HWIds, Is.Empty);
        Assert.That(write.Addresses, Is.Empty);
        Assert.That(write.ExpirationTime - write.BanTime, Is.EqualTo(TimeSpan.FromHours(2)).Within(TimeSpan.FromSeconds(1)));
        Assert.That(write.Reason, Is.EqualTo("Test"));
    }

    [Test]
    public async Task RejectsAmbiguityAccountChangesAndExistingBans()
    {
        var cards = LoadCards("ru-RU");
        var first = new CMUBanPlayer(Guid.NewGuid(), "Pilot", "Vega", DateTime.UtcNow, false);
        var second = first with { Id = Guid.NewGuid() };
        var db = new Mock<IServerDbManager>();
        var bans = new Mock<IBanManager>();
        var actions = new CMUDiscordBans(db.Object, bans.Object, cards, CancellationToken.None);
        db.Setup(d => d.GetCMUBanModerator(1)).ReturnsAsync(new CMUBanModerator(Guid.NewGuid(), "Moderator"));
        db.Setup(d => d.FindCMUBanPlayers("Vega", true)).ReturnsAsync([first, second]);
        db.Setup(d => d.FindCMUBanPlayers("Pilot", false)).ReturnsAsync([first, second]);
        Assert.That(Buttons(await actions.Execute(1, CMUBanCards.Character, "Vega")), Has.Length.EqualTo(2));
        Assert.That((await actions.Execute(1, CMUBanCards.Issue, "Pilot", "0", "Test")).Buttons, Is.Null);

        foreach (var changed in new[] { second, first with { AlreadyBanned = true } })
        {
            db.Setup(d => d.FindCMUBanPlayers("Pilot", false)).ReturnsAsync([first]);
            var preview = await actions.Execute(1, CMUBanCards.Issue, "Pilot", "0", "Test");
            db.Setup(d => d.FindCMUBanPlayers("Pilot", false)).ReturnsAsync([changed]);
            await actions.Execute(1, Buttons(preview).First().CustomId);
        }
        bans.Verify(b => b.CreateServerBanAsync(It.IsAny<CreateServerBanInfo>()), Times.Never);
    }

    private static ButtonComponent[] Buttons(CMUBanCard card) => card.Buttons!.Components
        .OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().ToArray();

    private static CMUBanCards LoadCards(string language)
    {
        var loc = IoCManager.Resolve<ILocalizationManager>();
        var culture = new CultureInfo(language, false);
        if (loc.HasCulture(culture))
        {
            loc.SetCulture(culture);
            return new CMUBanCards(loc);
        }
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, "Content.CMU", "Resources")))
            folder = folder.Parent;
        var root = new MemoryContentRoot();
        foreach (var (project, name) in new[]
                 {
                     ("Content.CMU", "CMU14/discord/bans.ftl"),
                     ("Content.RUMC", "_RuMC14/moderation/registry.ftl"),
                 })
        {
            var file = $"Locale/{language}/{name}";
            root.AddOrUpdateFile(new ResPath(file), File.ReadAllBytes(Path.Combine(folder!.FullName, project, "Resources", file)));
        }
        IoCManager.Resolve<IResourceManager>().AddRoot(new ResPath("/"), root);
        loc.Initialize();
        loc.LoadCulture(culture);
        loc.SetCulture(culture);
        return new CMUBanCards(loc);
    }
}

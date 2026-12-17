using System.Net;
using System.Text.Json;
using Content.DiscordBot;
using Content.DiscordBot.Modules;
using Discord;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class ForumActionsTests
{
    private static readonly Guid Server = Guid.NewGuid();
    private static readonly Guid Player = Guid.NewGuid();
    private static readonly NexusForumBinding Thread = new(83, 83, Server, 222, 42, Player);
    private static readonly NexusAccess All = new(true, true, true, true, true, true);
    private static readonly NexusAccess OnlyTickets = new(true, false, false, false, false, false);
    private const ulong Admin = 129;

    private sealed class Game
    {
        public NexusAccess Rights = All;
        public Guid Instance = Server;
        public Guid Owner = Player;
        public int Round = 222;
        public int Id = 42;
        public string Actor = "admin";
        public string HistoryActor = "admin";
        public string Status = "Claimed";
        public bool Mine = true;
        public string Version = "v1";
        public bool Conflict;
        public List<string> Reads { get; } = [];
        public List<JsonElement> Writes { get; } = [];

        public Task<(HttpStatusCode, string)> Send(ulong actor, string route, object? body)
        {
            Assert.That(actor, Is.EqualTo(Admin));
            if (body != null)
            {
                Assert.That(route, Is.EqualTo("tickets/action"));
                Writes.Add(JsonSerializer.SerializeToElement(body));
                return Task.FromResult(Conflict
                    ? (HttpStatusCode.Conflict, "ticket state changed")
                    : (HttpStatusCode.OK, "{}"));
            }

            Reads.Add(route);
            object result;
            if (route == "session")
                result = new { access = Rights, instance = Instance, actorKey = Actor };
            else if (route == $"tickets/history?ticket=42&player={Player:D}")
                result = new
                {
                    instance = Instance, round = Round, actorKey = HistoryActor,
                    ticket = new { id = Id, player = Owner, playerName = "Mistral", claimedByMe = Mine,
                        status = Status, version = Version, canAcknowledge = Status == "Open", canAssign = Mine,
                        openedAt = "2026-12-17T12:00:00Z", online = false },
                    history = new[] { new { kind = "player", body = "Где шлюз?", authorName = "Mistral" } }, total = 1,
                };
            else
                throw new AssertionException(route);
            return Task.FromResult((HttpStatusCode.OK, JsonSerializer.Serialize(result)));
        }

        public Task<NexusForumChoice> Prepare(string action, NexusForumBinding? binding = null) =>
            new NexusForumActions(Send).PrepareAsync(Admin, binding ?? Thread, action);
    }

    [TestCase("reply", "Claimed")]
    [TestCase("comment", "Claimed")]
    [TestCase("close", "Claimed")]
    [TestCase("assign", "Claimed")]
    [TestCase("reopen", "Closed")]
    public async Task PrivateModalBoundToOneAdministratorAndOneTicket(string name, string state)
    {
        var game = new Game { Status = state };
        var step = (await game.Prepare(name)).Action!;
        Assert.That(step.Action, Is.EqualTo(name));
        var panels = new NexusPanels(TimeProvider.System);
        var modal = panels.ForumForm(Admin, step);
        Assert.That(modal.CustomId, Does.StartWith("nxf:").And.EndWith(":forum"));
        Assert.That(modal.CustomId, Does.Not.Contain(Player.ToString()));
        Assert.That(panels.Take(Admin + 1, modal.CustomId, null, true), Is.Null);
        Assert.That(panels.Take(Admin, modal.CustomId, null, true), Is.EqualTo(step));
        Assert.That(panels.Take(Admin, modal.CustomId, null, true), Is.Null);

        var workflow = new NexusWorkflow(game.Send);
        var preview = await workflow.Run(Admin, NexusForms.Read(step, "Delta"), "");
        Assert.That(game.Writes, Is.Empty);
        var confirm = preview.Panel.Options.Values.Single(s => s.Confirm);
        await workflow.Run(Admin, confirm, "");
        var sent = game.Writes.Single();
        Assert.That(sent.GetProperty("Player").GetGuid(), Is.EqualTo(Player));
        Assert.That(sent.GetProperty("Instance").GetGuid(), Is.EqualTo(Server));
        Assert.That(sent.GetProperty("Id").GetInt32(), Is.EqualTo(42));
        Assert.That(sent.GetProperty("Round").GetInt32(), Is.EqualTo(222));
        Assert.That(sent.GetProperty("ExpectedVersion").GetString(), Is.EqualTo("v1"));
        Assert.That(sent.GetProperty("ExpectedActor").GetString(), Is.EqualTo("admin"));
        Assert.That(sent.GetProperty("Action").GetString(), Is.EqualTo(name));
        Assert.That(sent.GetProperty("Confirmed").GetBoolean(), Is.True);
    }

    // CMU14 Nexus Begin: interaction responses from the application can have a webhook origin.
    [Test]
    public void PublicButtonsAndPrivateControlsRequireTheRightOrigin()
    {
        const ulong bot = 401;
        const string root = "nxfm:reply:marker";
        const string panel = "nx:panel:2";
        const string modal = "nxf:panel:forum";
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, root, bot, MessageSource.Bot), Is.True);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, root, bot, MessageSource.Webhook), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, root, bot + 1, MessageSource.Bot), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, panel, bot, MessageSource.Bot), Is.True);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, panel, bot, MessageSource.Webhook), Is.True);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, panel, bot + 1, MessageSource.Webhook), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot + 1, panel, bot, MessageSource.Webhook), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, panel, bot, MessageSource.User), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, panel, null, null), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, modal, null, null), Is.True);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot + 1, modal, null, null), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, modal, bot, MessageSource.Webhook), Is.False);
    }

    [Test]
    public void EphemeralSystemResponseAcceptsOnlyTheOwnersSingleUseDutyButton()
    {
        const ulong bot = 401;
        const MessageFlags ephemeral = MessageFlags.Ephemeral;
        var recovery = NexusInteractions.Recovery(Admin).Components.Single().Components.OfType<ButtonComponent>().Single();
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, recovery.CustomId, bot, MessageSource.System, ephemeral), Is.True);
        var panels = new NexusPanels(TimeProvider.System);
        var panel = NexusAlerts.Render(NexusAlerts.Settings(NexusView.Queue()), OnlyTickets, new());
        panels.Keep(Admin, panel);
        var id = panel.Controls.Components.SelectMany(row => row.Components).OfType<ButtonComponent>()
            .Single(b => b.Label == "Дежурить 2 часа").CustomId;

        Assert.That(NexusInteractions.AcceptsControl(bot, bot, id, bot, MessageSource.System, ephemeral), Is.True);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, id, bot, MessageSource.System), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, id, bot, MessageSource.System, MessageFlags.SuppressEmbeds), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, id, bot + 1, MessageSource.System, ephemeral), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot + 1, id, bot, MessageSource.System, ephemeral), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, id, bot, MessageSource.User, ephemeral), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, "nxfm:reply:marker", bot, MessageSource.System, ephemeral), Is.False);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, "nx:reopen", bot, MessageSource.System, ephemeral), Is.False);
        Assert.That(panels.Take(Admin + 1, id, null), Is.Null);
        Assert.That(panels.Take(Admin, id, null)?.Action, Is.EqualTo("duty-on"));
        Assert.That(panels.Take(Admin, id, null), Is.Null);
    }

    [TestCase("reply")]
    [TestCase("comment")]
    public async Task OnlyTheOwnerCanEditAndConfirmAPrivateForumPreviewOnce(string action)
    {
        const ulong bot = 401;
        var game = new Game();
        var workflow = new NexusWorkflow(game.Send);
        var panels = new NexusPanels(TimeProvider.System);
        var direct = panels.ForumForm(Admin, (await game.Prepare(action)).Action!);
        var form = panels.Take(Admin, direct.CustomId, null, true)!;
        var original = await workflow.Run(Admin, NexusForms.Read(form, "Первый вариант"), "");
        panels.Keep(Admin, original.Panel);

        static string Button(NexusPanel panel, bool confirm)
        {
            var key = panel.Options.Single(o => confirm ? o.Value.Confirm : o.Value.UsesForm).Key;
            return panel.Controls.Components.SelectMany(row => row.Components).OfType<ButtonComponent>()
                .Single(b => b.CustomId == $"nx:{panel.Key}:{key}").CustomId;
        }

        var edit = Button(original.Panel, false);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, edit, bot, MessageSource.Webhook), Is.True);
        Assert.That(panels.Take(Admin + 1, edit, null), Is.Null);
        var nested = NexusForms.Create(panels.Take(Admin, edit, null)!, edit);
        Assert.That(nested.CustomId, Does.Not.EndWith(":forum"));
        var corrected = panels.Take(Admin, nested.CustomId, null, true)!;
        Assert.That(panels.Take(Admin, Button(original.Panel, true), null), Is.Null);
        var revised = await workflow.Run(Admin, NexusForms.Read(corrected, "Исправленный текст"), "");
        panels.Keep(Admin, revised.Panel);
        Assert.That(game.Writes, Is.Empty);

        var send = Button(revised.Panel, true);
        Assert.That(NexusInteractions.AcceptsControl(bot, bot, send, bot, MessageSource.Webhook), Is.True);
        Assert.That(panels.Take(Admin + 1, send, null), Is.Null);
        var submit = panels.Take(Admin, send, null)!;
        Assert.That(panels.Take(Admin, send, null), Is.Null);
        await workflow.Run(Admin, submit, "");
        var request = game.Writes.Single();
        Assert.That(request.GetProperty("Text").GetString(), Is.EqualTo("Исправленный текст"));
        Assert.That(request.GetProperty("Action").GetString(), Is.EqualTo(action));
        Assert.That(request.GetProperty("Confirmed").GetBoolean(), Is.True);
    }
    // CMU14 End

    [TestCase("claim", "Open")]
    [TestCase("acknowledge", "Open")]
    [TestCase("release", "Claimed")]
    public async Task QuickActionsUseCurrentRightsAndVersion(string name, string state)
    {
        var game = new Game { Status = state, Mine = state == "Claimed" };
        var choice = await game.Prepare(name);
        Assert.That(choice.Action!.Writes, Is.True);
        Assert.That(game.Writes, Is.Empty);
        await new NexusWorkflow(game.Send).Run(Admin, choice.Action!, "");
        Assert.That(game.Writes.Single().GetProperty("Action").GetString(), Is.EqualTo(name));
    }

    [TestCase("notes", "staff/notes")]
    [TestCase("penalties", "staff/penalties")]
    [TestCase("player", "staff/profile")]
    [TestCase("logs", "staff/logs")]
    public async Task StaffToolsRemainPrivateAndRoleScoped(string name, string route)
    {
        var game = new Game();
        var target = (await game.Prepare(name)).Action!.View;
        Assert.That(target.Route, Is.EqualTo(route));
        Assert.That(target.Player, Is.EqualTo(Player));
        Assert.That(target.ActorKey, Is.EqualTo("admin"));
        Assert.That(target.Back!.Ticket, Is.EqualTo(42));
        if (name == "logs")
            Assert.That(target.Query, Does.Contain("from=").And.Contain("until="));
        game.Rights = OnlyTickets;
        var denied = await game.Prepare(name);
        Assert.That(denied.Action, Is.Null);
        Assert.That(denied.Screen.Panel.Options.Values.Any(o => o.View.Route == route), Is.False);
        Assert.That(game.Writes, Is.Empty);
    }

    [Test]
    public async Task NoAuthorityFromForumVisibilityOrThreadName()
    {
        var game = new Game { Rights = All with { Tickets = false } };
        Assert.That((await game.Prepare("reply")).Action, Is.Null);
        Assert.That(game.Reads, Is.EqualTo(new[] { "session" }));
        Assert.That((await game.Prepare("claim", Thread with { Header = 13 })).Action, Is.Null);
        Assert.That((await game.Prepare("server-ban")).Action, Is.Null);
        Assert.That(game.Reads.Count, Is.EqualTo(1));
        game.Rights = All;
        game.Mine = false;
        foreach (var action in new[] { "release", "close", "assign", "claim", "acknowledge", "reopen" })
            Assert.That((await game.Prepare(action)).Action, Is.Null, action);
        Assert.That(game.Writes, Is.Empty);
    }

    [Test]
    public async Task ReusedNumbersAfterRoundRestartAndRelinkingCannotWrite()
    {
        var game = new Game();
        var old = await game.Prepare("reply", Thread with { Instance = Guid.NewGuid() });
        Assert.That(old.Action, Is.Null);
        Assert.That(old.Screen.Panel.Options.Values.Any(s => s.View.Route == "tickets/archive"), Is.True);
        Assert.That(old.Screen.Panel.Options.Values.Any(s => s.Writes || s.UsesForm), Is.False);
        Assert.That((await game.Prepare("reply", Thread with { Round = 0 })).Action, Is.Null);
        game.Id++;
        Assert.That((await game.Prepare("reply")).Action, Is.Null);
        game.Id--;
        game.Owner = Guid.NewGuid();
        Assert.That((await game.Prepare("reply")).Action, Is.Null);
        game.Owner = Player;
        game.HistoryActor = "other";
        Assert.That((await game.Prepare("reply")).Action, Is.Null);
        game.HistoryActor = game.Actor;
        var form = (await game.Prepare("reply")).Action!;
        game.Actor = "changed";
        await new NexusWorkflow(game.Send).Run(Admin, form with { Text = "Текст", Confirm = true }, "");
        Assert.That(game.Writes, Is.Empty);
    }

    [Test]
    public async Task ConcurrentPlayerReplyReopensDraftOnceWithoutAutoResending()
    {
        var game = new Game { Conflict = true };
        var form = (await game.Prepare("reply")).Action!;
        game.Version = "v2";
        var result = await new NexusWorkflow(game.Send).Run(Admin, form with { Text = "Текст", Confirm = true }, "");
        var draft = PanelTests.Find(result.Panel, "Мой черновик")!;
        Assert.That(draft.View.Version, Is.EqualTo("v2"));
        Assert.That(draft.Text, Is.EqualTo("Текст"));
        Assert.That(draft.Confirm, Is.False);
        Assert.That(game.Writes.Count, Is.EqualTo(1));
    }

    [Test]
    public void DestinationRequiresExplicitStaffOverwritesAndNoOtherViewGrants()
    {
        var deny = new Overwrite(1, PermissionTarget.Role, new OverwritePermissions().Modify(viewChannel: PermValue.Deny));
        var staff = new Overwrite(2, PermissionTarget.Role, new OverwritePermissions().Modify(viewChannel: PermValue.Allow));
        var bot = new Overwrite(3, PermissionTarget.User, staff.Permissions);
        var other = new Overwrite(4, PermissionTarget.User, staff.Permissions);
        var extra = new Overwrite(5, PermissionTarget.Role, staff.Permissions);
        static bool Private(params Overwrite[] rules) => NexusDiscordForum.IsPrivate(rules, 1, 3, new HashSet<ulong> { 2 });
        Assert.That(Private(deny, staff, bot), Is.True);
        Assert.That(Private(deny, staff), Is.True);
        Assert.That(Private(deny), Is.False);
        Assert.That(Private(staff), Is.False);
        Assert.That(Private(deny, staff, other), Is.False);
        Assert.That(Private(deny, staff, extra), Is.False);
    }

    [Test]
    public void DeliveryRequiresSeparateOptInEvenIfOldWebhookExists()
    {
        const string prefix = "RUCM_NEXUS_AHELP_FORUM_";
        var env = new Dictionary<string, string> { [prefix + "WEBHOOK"] = "unused" };
        NexusForumSettings? Read() => NexusForumSettings.Read(name => env.GetValueOrDefault(name), 1);
        Assert.That(Read(), Is.Null);
        env[prefix + "ID"] = "12";
        Assert.Throws<FormatException>(() => Read());
        env[prefix + "ROLES"] = "2,3";
        env[prefix + "KEY"] = new string('a', 40);
        env[prefix + "STATE"] = TestContext.CurrentContext.WorkDirectory;
        Assert.That(Read()!.Forum, Is.EqualTo(12));
        env[prefix + "ID"] = "012";
        Assert.Throws<FormatException>(() => Read());
        env[prefix + "ID"] = "12";
        env["RUCM_NEXUS_API_TOKEN"] = env[prefix + "KEY"];
        Assert.Throws<FormatException>(() => Read());
        env["RUCM_NEXUS_API_TOKEN"] = new string('b', 40);
        env[prefix + "ROLES"] = "1,3";
        Assert.Throws<FormatException>(() => Read());
    }

    [Test]
    public void RecoveryKeysAreInvisibleAndRemainAttachedToEachPublicPost()
    {
        const string marker = "NX-0123456789ABCDEF";
        var e = new NexusForumEvent(Guid.NewGuid().ToString("N"), Server, 222, 42, Player, "Mistral",
            DateTimeOffset.UtcNow, "player", null, new string('*', 4000), "Open", null, true, false, "v1");
        var header = NexusDiscordForum.Wire(NexusForumCards.Header(e, marker));
        Assert.That(header.Card.Footer?.Text, Does.Not.Contain(marker));
        Assert.That(NexusDiscordForum.HasMarker(header.Controls!.Components, marker), Is.True);
        Assert.That(NexusDiscordForum.HasMarker(header.Controls.Components, marker + ".0"), Is.False);
        var posts = NexusForumCards.Messages(e, marker);
        Assert.That(posts.Count, Is.GreaterThan(1));
        for (var i = 0; i < posts.Count; i++)
        {
            var wire = NexusDiscordForum.Wire(posts[i]);
            Assert.That(wire.Card.Footer?.Text, Does.Not.Contain(marker));
            Assert.That(NexusDiscordForum.HasMarker(wire.Controls!.Components, marker + "." + i), Is.True);
            Assert.That(NexusDiscordForum.HasMarker(wire.Controls.Components, marker), Is.False);
            foreach (var b in wire.Controls.Components.SelectMany(row => row.Components).OfType<ButtonComponent>())
                Assert.That(b.CustomId, Does.StartWith("nxfm:").And.Length.LessThanOrEqualTo(100));
        }
    }

    [Test]
    public void FeedContractRejectsDuplicateCursorsAndInvalidDestinations()
    {
        var item = new NexusForumEvent(Guid.NewGuid().ToString("N"), Server, 0, 42, Player, "Mistral",
            DateTimeOffset.UtcNow, "player", null, "Где шлюз?", "Open", null, true, false, "v1");
        static byte[] Payload(params NexusForumEvent[] items) =>
            JsonSerializer.SerializeToUtf8Bytes(new NexusForumPage(items, false, false), JsonSerializerOptions.Web);
        Assert.That(NexusForumPage.Read(Payload(item), null).Events.Single(), Is.EqualTo(item));
        Assert.That(NexusForumPage.Path(item.Cursor), Is.EqualTo("nexus/v1/forum/events?cursor=" + item.Cursor));
        Assert.Throws<InvalidDataException>(() => NexusForumPage.Path("bad&player=1"));
        Assert.Throws<JsonException>(() => NexusForumPage.Read(Payload(item, item), null));
        Assert.Throws<JsonException>(() => NexusForumPage.Read(Payload(item), item.Cursor));
        Assert.Throws<JsonException>(() => NexusForumPage.Read(Payload(item with { Kind = "invalid" }), null));
        Assert.Throws<JsonException>(() => NexusForumPage.Read(Payload(item with { Ticket = 0 }), null));
        Assert.Throws<JsonException>(() => NexusForumPage.Read(Payload(item with { Player = Guid.Empty }), null));
        Assert.Throws<JsonException>(() => NexusForumPage.Read(Payload(item with { Round = 10, PreviousRound = 0 }), null));
        var start = item with { Kind = "status", Round = 1, PreviousRound = 0 };
        Assert.That(NexusForumPage.Read(Payload(start), null).Events[0].PreviousRound, Is.Zero);
    }
}

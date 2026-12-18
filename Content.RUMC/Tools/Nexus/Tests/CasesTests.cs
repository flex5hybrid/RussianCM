using System.Net;
using System.Text.Json;
using Content.DiscordBot.Modules;
using Discord;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class CasesTests
{
    private static readonly Guid Instance = Guid.NewGuid();
    private static readonly Guid Player = Guid.NewGuid();
    private static readonly NexusView Profile = NexusView.Profile with { Instance = Instance, ActorKey = "linked" };
    private static readonly NexusAccess Staff = new(false, false, false, true, false, false);
    private static readonly NexusAccess Personal = Staff with { Penalties = false };

    private static JsonElement Data(string status = "open", bool review = true, bool canApply = true) =>
        JsonSerializer.SerializeToElement(new
        {
            instance = Instance, review, reason = new string('*', 500), more = false,
            cases = new[] { new
            {
                id = 73, version = 7, subject = "Блокировка №15", player = Player, account = "Orion",
                status, kind = "appeal", canApply, updated = DateTimeOffset.UtcNow,
                history = Enumerable.Range(1, 4).Select(i =>
                    new { action = "case-comment", text = i + new string('*', 999), time = DateTimeOffset.UtcNow }),
            } },
        });

    private static NexusView Open(bool staff)
    {
        var list = NexusCases.List(Profile, staff);
        var panel = NexusCases.Render(list, Data(), staff ? Staff : Personal);
        return panel.Options.Values.Single(entry => entry.View.Selected?.Id == 73).View;
    }

    private static NexusStep Button(NexusPanel panel, string label)
    {
        var component = panel.Controls.Components.SelectMany(row => row.Components).OfType<ButtonComponent>()
            .Single(button => button.Label == label);
        return panel.Options[component.CustomId.Split(':')[2]];
    }

    [TestCase(true, true, false, true, true)]
    [TestCase(true, true, false, false, false)]
    [TestCase(true, true, true, true, false)]
    [TestCase(true, false, false, true, false)]
    [TestCase(false, true, false, true, false)]
    public void RoleRequestOnlyForMissingEnforcedGrant(bool whitelisted, bool whitelistEnabled, bool hasAccess,
        bool canApply, bool available)
    {
        var view = Profile with { Route = "profile/progress", Query = "role=Pilot" };
        var data = JsonSerializer.SerializeToElement(new
            { roleId = "Pilot", role = "Пилот", whitelisted, whitelistEnabled, hasAccess, canApply });
        var panel = new NexusPanel(new EmbedBuilder().WithTitle("Пилот").Build());
        NexusCases.RoleButton(panel, view, data, 0);
        Assert.That(panel.Options.Count, Is.EqualTo(available ? 1 : 0));
        if (!available)
            return;
        var step = Button(panel, "Подать заявку на допуск");
        var form = NexusCases.Create(step, "nx:panel:1");
        Assert.That(form.CustomId, Is.EqualTo("nxf:panel:1"));
        Assert.Throws<NexusNotice>(() => NexusCases.Mutation(step));
        Assert.Throws<NexusNotice>(() => NexusCases.Read(step, "  "));
        var preview = NexusCases.Preview(NexusCases.Read(step, "Опыт\nпилота"));
        Assert.That(preview.Card.Description, Does.Contain("вайтлист").And.Contain("требования к персонажу"));
        Assert.That(preview.Card.Description, Does.Not.Contain("GOVFOR"));
        var confirmed = Button(preview, "Подать заявку");
        var write = NexusCases.Mutation(confirmed);
        Assert.That(write.Path, Is.EqualTo("cases/action"));
        var body = JsonSerializer.SerializeToElement(write.Body);
        Assert.That(body.GetProperty("Role").GetString(), Is.EqualTo("Pilot"));
        Assert.That(body.GetProperty("ExpectedActor").GetString(), Is.EqualTo("linked"));
        Assert.That(body.GetProperty("Text").GetString(), Is.EqualTo("Опыт пилота"));
        Assert.That(body.GetProperty("Id").GetInt32(), Is.Zero);
        var after = NexusCases.After(confirmed, """{"id":71}""");
        Assert.That(after.Path, Is.EqualTo("cases/self?id=71"));
        Assert.That(after.Back?.Route, Is.EqualTo("cases/self"));
    }

    [Test]
    public async Task PersonalWorkflowConfirmsOneRoleRequestAndOpensItsHistory()
    {
        var calls = new List<string>();
        var workflow = new NexusWorkflow((actor, path, body) =>
        {
            Assert.That(actor, Is.EqualTo(11UL));
            calls.Add(path);
            if (path == "cases/action")
            {
                var sent = JsonSerializer.SerializeToElement(body);
                Assert.That(sent.GetProperty("ExpectedActor").GetString(), Is.EqualTo("linked"));
                Assert.That(sent.GetProperty("Instance").GetGuid(), Is.EqualTo(Instance));
                Assert.That(sent.GetProperty("Role").GetString(), Is.EqualTo("Pilot"));
                Assert.That(sent.GetProperty("Confirmed").GetBoolean(), Is.True);
            }
            else
                Assert.That(body, Is.Null);
            object result = path switch
            {
                "session" => new { instance = Instance, actorKey = "linked", access = Personal },
                "cases/self?filter=all" => new { instance = Instance, cases = Array.Empty<object>() },
                "profile/roles?whitelist=true" => new { total = 1, whitelistEnabled = true,
                    roles = new[] { new { id = "Pilot", name = "Пилот", whitelisted = true, hasAccess = false, canApply = true } } },
                "profile/progress?role=Pilot" => new { roleId = "Pilot", role = "Пилот", whitelisted = true,
                    hasAccess = false, canApply = true, govforTraining = true, whitelistEnabled = true, requirements = Array.Empty<object>() },
                "cases/action" => new { id = 73, code = "recorded" },
                "cases/self?id=73" => new { instance = Instance, cases = new[] { new {
                    id = 73, version = 1, kind = "role", status = "open", subject = "Пилот", govforTraining = true,
                    history = new[] { new { action = "case-role", text = "Есть опыт пилота." } },
                } } },
                _ => throw new AssertionException(path),
            };
            return Task.FromResult((HttpStatusCode.OK, JsonSerializer.Serialize(result)));
        });
        async Task<NexusPanel> Run(NexusStep step) => (await workflow.Run(11, step, "")).Panel;
        var list = await Run(new NexusStep(NexusCases.List(NexusView.Profile, false)));
        var roles = await Run(Button(list, "Роли по заявке"));
        var role = await Run(roles.Options.Values.Single(step => step.View.Route == "profile/progress"));
        var apply = Button(role, "Подать заявку на допуск");
        Assert.That(apply.UsesForm, Is.True);
        var preview = await Run(NexusForms.Read(apply, "Есть опыт пилота."));
        Assert.That(preview.Card.Description, Does.Contain("допуск инструктора"));
        Assert.That(calls, Does.Not.Contain("cases/action"));
        var receipt = await Run(Button(preview, "Подать заявку"));
        Assert.That(calls.Count(path => path == "cases/action"), Is.EqualTo(1));
        Assert.That(calls.Last(), Is.EqualTo("cases/self?id=73"));
        Assert.That(receipt.Card.Title, Does.Contain("Допуск №73"));
        // Discord.Net escapes the final full stop in user-supplied Markdown.
        Assert.That(receipt.Card.Fields.Single(field => field.Name == "Игрок").Value, Is.EqualTo(@"Есть опыт пилота\."));
        Assert.That(receipt.Card.Fields.Any(field => field.Value.Contains("Личное дело")), Is.True);
        Assert.That(Button(receipt, "К заявкам").View.Path, Is.EqualTo("cases/self?filter=all"));
    }

    [Test]
    public void AppealBindsTheSelectedPersonalPenaltyWithoutAnArbitraryPlayer()
    {
        var view = Profile with { Route = "penalties/self", Selected = new(15, "Server") };
        var panel = new NexusPanel(new EmbedBuilder().WithTitle("Наказание").Build());
        var penalty = JsonSerializer.SerializeToElement(new { id = 15, kind = "Server", active = true });
        NexusCases.AppealButton(panel, view with { Route = "staff/penalties" }, penalty, 1);
        NexusCases.AppealButton(panel, view with { Selected = new(18, "Server") }, penalty, 1);
        NexusCases.AppealButton(panel, view, JsonSerializer.SerializeToElement(new { id = 15, active = false }), 1);
        Assert.That(panel.Options, Is.Empty);
        NexusCases.AppealButton(panel, view, penalty, 1);
        var appeal = Button(panel, "Обжаловать в Nexus") with { Confirm = true, Text = "Пересмотрите запись" };
        var body = JsonSerializer.SerializeToElement(NexusCases.Mutation(appeal).Body);
        Assert.That(body.GetProperty("Ban").GetInt32(), Is.EqualTo(15));
        Assert.That(body.TryGetProperty("Player", out _), Is.False);
    }

    [Test]
    public void PlayerOnlySeesOwnOptionsAndCanNavigateFullHistory()
    {
        var view = Open(false);
        var panel = NexusCases.Render(view, Data(), Personal);
        Assert.That(panel.Card.Description, Does.Not.Contain("Orion"));
        Assert.That(panel.Card.Fields.All(field => field.Value.Length <= 1024), Is.True);
        Assert.That(panel.Card.Length, Is.LessThanOrEqualTo(6000));
        Assert.That(panel.Options.Values.Any(step => step.Action == "case-approve"), Is.False);
        Assert.That(Button(panel, "Дополнить").Action, Is.EqualTo("case-comment"));
        Assert.That(Button(panel, "Отозвать").Action, Is.EqualTo("case-withdraw"));
        var older = NexusCases.Render(Button(panel, "Старее →").View, Data(), Personal);
        Assert.That(Button(older, "← Новее").View.Slice, Is.Zero);
        Assert.That(Button(older, "К заявкам").View, Is.EqualTo(view.Back));
        Assert.Throws<NexusNotice>(() => NexusCases.Render(view with { Instance = Guid.NewGuid() }, Data(), Personal));
    }

    [Test]
    public void ApprovalIsNotApplicationAndRequiresVersionedConfirmation()
    {
        var view = Open(true);
        Assert.Throws<NexusNotice>(() => NexusCases.Render(view, Data(), Personal));
        var review = NexusCases.Render(view, Data(), Staff);
        var approve = Button(review, "Одобрить");
        Assert.That(approve.Action, Is.EqualTo("case-approve"));
        Assert.That(review.Options.Values.Any(o => o.Action == "case-apply"), Is.False);
        var preview = NexusCases.Preview(approve with { Text = "Проверено" });
        var write = NexusCases.Mutation(Button(preview, "Одобрить"));
        var body = JsonSerializer.SerializeToElement(write.Body);
        Assert.That(body.GetProperty("Version").GetInt32(), Is.EqualTo(7));
        Assert.That(body.GetProperty("Action").GetString(), Is.EqualTo("case-approve"));
        Assert.Throws<NexusNotice>(() => NexusCases.Mutation(approve with { Confirm = true, Version = null }));
        var apply = NexusCases.Render(view, Data("approved"), Staff);
        Assert.That(Button(apply, "Снять наказание").Action, Is.EqualTo("case-apply"));
        var manual = NexusCases.Render(view, Data("approved", canApply: false), Staff);
        Assert.That(manual.Options.Values.Any(o => o.Action == "case-apply"), Is.False);
        Assert.That(Button(manual, "Проверить исполнение").Action, Is.EqualTo("case-check"));
        foreach (var restricted in new[] { Data(review: false), Data("applied"), Data("withdrawn"), Data("rejected"),
                     Data("available"), Data("expired") })
        {
            var panel = NexusCases.Render(view, restricted, Staff);
            Assert.That(panel.Options.Values.Any(o => o.Action.StartsWith("case-", StringComparison.Ordinal)), Is.False);
        }
        Assert.That(NexusCases.Error(HttpStatusCode.Conflict, """{"code":"stale"}"""), Does.Contain("изменилась"));
    }
}

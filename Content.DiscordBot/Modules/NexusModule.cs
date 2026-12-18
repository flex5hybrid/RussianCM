using System.Net;
using System.Text.Json;
using Discord;
using Discord.Interactions;

namespace Content.DiscordBot.Modules;

public sealed class NexusMemberModule(NexusGateway gateway, NexusSubscriptions notifications) : InteractionModuleBase<SocketInteractionContext>
{
    internal const string Name = "RuCM · Игровой профиль";

    [UserCommand(Name)]
    public Task Inspect(IUser member) => NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications,
        member.Id == Context.User.Id ? NexusView.Profile :
            new NexusView("staff/profile", "Профиль игрока", $"player={member.Id}"));
}

[Group("nexus", "Профиль и обращения RussianCM")]
public sealed class NexusModule(NexusGateway gateway, NexusSubscriptions notifications) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("subscribe", "Включить или отключить личные уведомления RuCM")]
    public async Task Subscribe(bool enabled, string role = "")
    {
        await DeferAsync(ephemeral: true);
        string? key = null;
        if (enabled)
        {
            try
            {
                var response = await gateway.SendAsync(Context.User.Id, "session");
                if (response.Status != HttpStatusCode.OK)
                {
                    await Display(response.Status, response.Body, "Уведомления", "session");
                    return;
                }
                using var session = JsonDocument.Parse(response.Body);
                key = NexusCards.Text(session.RootElement, "watchKey");
                if (string.IsNullOrWhiteSpace(key))
                    throw new JsonException();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                await FollowupAsync("Не удалось проверить привязку. Попробуй позже.", ephemeral: true);
                return;
            }
        }
        var status = await notifications.ConfigureAsync(Context.User.Id, enabled, enabled ? role.Trim() : "", key);
        await FollowupAsync(status, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("panel", "Открыть личный кабинет или дежурство с кнопками")]
    public Task Panel() => NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications, NexusView.Home);

    [SlashCommand("status", "Проверить привязку, игровые права и связь с сервером")]
    public Task Status() => NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications, new("status", "Мой доступ"));

    [SlashCommand("server", "Узнать карту, онлайн и свободные места для входа")]
    public Task Server() => NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications, NexusLive.Server(NexusView.Profile));

    [SlashCommand("career", "Подобрать ближайшие роли и проверить требования")]
    public Task Career() => Show("profile/career", "Карьера");

    [SlashCommand("activity", "Игровое время и активность за неделю или 30 дней")]
    public Task Activity() => Show("profile/activity?days=7", "Активность");

    [SlashCommand("cases", "Открыть мои заявки на допуск и апелляции")]
    public Task Cases() => NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications, NexusCases.List(NexusView.Profile, false));

    [SlashCommand("guide", "Поиск по правилам RuCM и переход к обучению и обновлениям")]
    public Task Guide() => NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications,
        new("project", "Правила RuCM", "section=rules", Back: NexusView.Profile));

    [SlashCommand("profile", "Мой профиль, персонажи, роли и история раундов")]
    public Task Profile(int page = 1) => NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications,
        NexusView.Profile with { Page = Page(page), Details = page > 1 });


    [SlashCommand("progress", "Проверить требования по игровому времени")]
    public Task Progress(string role) => Show($"profile/progress?role={Uri.EscapeDataString(role)}", "Требования роли");

    [SlashCommand("public", "Показать разрешённые публичные данные аккаунта")]
    public Task Public(string account) => Show($"profile/public?name={Uri.EscapeDataString(account)}", "Публичный профиль");

    [SlashCommand("staff-profile", "Показать административный профиль по имени, UUID или Discord ID")]
    public Task StaffProfile(string player, int page = 1) =>
        Show($"staff/profile?player={Uri.EscapeDataString(player)}", "Административный профиль", page);

    [SlashCommand("rounds", "Показать завершённые раунды с вашим участием")]
    public Task Rounds(int page = 1) => Show("rounds/self", "Завершённые раунды", page);

    [SlashCommand("penalties", "Показать ваши игровые наказания")]
    public Task Penalties(int page = 1) => Show("penalties/self", "Мои наказания", page);

    [SlashCommand("staff-penalties", "Показать игровые наказания по имени, UUID или Discord ID")]
    public Task StaffPenalties(string player, int page = 1) =>
        Show($"staff/penalties?player={Uri.EscapeDataString(player)}", "Игровые наказания", page);

    [SlashCommand("moderate", "Изменить служебную заметку или наказание")]
    public async Task Moderate([Summary(description: "Аккаунт, игровой UUID или Discord ID")] string player,
        ModerationAction action, [Summary(description: "Текст заметки или причина действия")] string reason,
        [Summary(description: "Подтвердить действие с выбранным игровым аккаунтом")] bool confirm,
        [Summary(description: "Номер существующей записи")] int id = 0,
        [Summary(description: "Для наказания укажи минуты от 1 до 525600 или 0 для бессрочного срока")] int? minutes = null,
        [Summary(description: "Код роли. В /nexus panel можно найти роль по названию")] string role = "",
        [Summary(description: "Версия заметки. В /nexus panel подставляется автоматически")] string revision = "")
    {
        player = player.Trim();
        role = role.Trim();
        reason = reason.Trim().ReplaceLineEndings(" ").Replace('\t', ' ');
        if (!confirm || player.Length == 0 || reason.Length is 0 or > 1000 || reason.Any(char.IsControl))
        {
            await RespondAsync("Укажи аккаунт, причину до 1000 символов и подтверди действие. Ничего не изменено.", ephemeral: true);
            return;
        }
        if (action is ModerationAction.ServerBan or ModerationAction.RoleBan or ModerationAction.EditBan &&
            minutes is not (>= 0 and <= 525600))
        {
            await RespondAsync("Явно укажи срок в минутах от 1 до 525600. Для бессрочной блокировки укажи 0.", ephemeral: true);
            return;
        }
        if (action == ModerationAction.RoleBan && role.Length is 0 or > 100)
        {
            await RespondAsync("Выбери должность в разделе «Наказания» через /nexus panel или укажи код роли.", ephemeral: true);
            return;
        }
        if (action is ModerationAction.EditBan or ModerationAction.Pardon)
        {
            await NexusInteractions.ReviewPenaltyAsync(Context.Interaction, gateway, notifications, player, id,
                action == ModerationAction.EditBan ? "edit-ban" : "pardon", reason, minutes);
            return;
        }
        if (action is ModerationAction.EditNote or ModerationAction.ArchiveNote && (id <= 0 || string.IsNullOrWhiteSpace(revision)))
        {
            await Show($"staff/notes?player={Uri.EscapeDataString(player)}", "Выбери заметку для изменения");
            return;
        }

        Guid.TryParse(player, out var target);
        DateTimeOffset? noteRevision = null;
        if (!string.IsNullOrEmpty(revision))
        {
            if (!DateTimeOffset.TryParse(revision, out var parsedRevision))
            {
                await RespondAsync("Открой заметки через /nexus panel и выбери запись для правки. Версия подставится автоматически.", ephemeral: true);
                return;
            }

            noteRevision = parsedRevision;
        }

        await DeferAsync(ephemeral: true);
        try
        {
            var response = await gateway.SendAsync(Context.User.Id, "session");
            if (response.Status != HttpStatusCode.OK)
            {
                await Display(response.Status, response.Body, "Модерация", "session");
                return;
            }

            using var document = JsonDocument.Parse(response.Body);
            if (!Field(document.RootElement, "instance", out var instance))
                throw new JsonException("Missing Nexus instance.");

            var token = Context.Interaction.Id;
            var payload = new
            {
                Instance = instance.GetGuid(), Player = target, Target = target == Guid.Empty ? player : null,
                ExpectedActor = NexusCards.Text(document.RootElement, "actorKey"),
                OperationId = new Guid((int) token, (short) (token >> 32), (short) (token >> 48),
                    0x52, 0x75, 0x43, 0x4d, 0x4e, 0x58, 0, 2),
                Action = action switch
                {
                    ModerationAction.AddNote => "add-note",
                    ModerationAction.EditNote => "edit-note",
                    ModerationAction.ArchiveNote => "archive-note",
                    ModerationAction.ServerBan => "server-ban",
                    ModerationAction.RoleBan => "role-ban",
                    _ => throw new ArgumentOutOfRangeException(nameof(action)),
                },
                Reason = reason, Confirmed = confirm, Id = id, Role = role, Minutes = minutes ?? 0, Revision = noteRevision,
            };
            response = await gateway.SendAsync(Context.User.Id, "staff/moderation", payload);
            await Display(response.Status, response.Body, "Модерация", "staff/moderation", NexusResponses.StaffAccess(action switch
            {
                ModerationAction.AddNote or ModerationAction.EditNote or ModerationAction.ArchiveNote => "EditNotes",
                _ => "Ban",
            }));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            await FollowupAsync("Ответ шлюза не получен. Проверьте запись перед повторной отправкой.", ephemeral: true);
        }
    }

    public enum ModerationAction { AddNote, EditNote, ArchiveNote, ServerBan, RoleBan, EditBan, Pardon }

    [SlashCommand("find", "Найти игрока по имени, UUID или Discord ID")]
    public Task Find(string query, int page = 1) => Show($"staff/find?q={Uri.EscapeDataString(query)}", "Поиск аккаунтов", page);

    [SlashCommand("notes", "Показать служебные заметки по имени, UUID или Discord ID")]
    public Task Notes(string player, int page = 1) =>
        Show($"staff/notes?player={Uri.EscapeDataString(player)}", "Служебные заметки", page);

    [SlashCommand("my-ticket", "Показать ваше обращение и ответы в текущем раунде")]
    public Task MyTicket(int page = 1, bool export = false) =>
        Show("tickets/self", "Моё обращение", page, export);

    [SlashCommand("tickets", "Показать обращения текущего раунда")]
    public Task Tickets(int page = 1) => NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications,
        NexusView.Queue() with { Page = Page(page) });


    [SlashCommand("ticket", "Открыть обращение по номеру или имени игрока")]
    public Task Ticket(string player, int page = 1, bool export = false) =>
        Show($"tickets/history?{TicketLookup(player)}", "Переписка", page, export);

    [SlashCommand("archive", "Показать сохранённую историю ахелпа")]
    public Task Archive(int round, int ticket, string player, int page = 1) =>
        Show($"tickets/archive?round={round}&ticket={ticket}&player={Uri.EscapeDataString(player)}",
            "Архив обращения", page);

    [SlashCommand("logs", "Показать страницу игровых журналов раунда")]
    public Task Logs(int round = 0, int before = 0, bool export = false)
    {
        var cursor = before > 0 ? $"&before={before}" : "";
        return Show($"staff/logs?round={round}{cursor}", "Игровые журналы", export: export);
    }

    [SlashCommand("metrics", "Показать статистику обращений текущего раунда")]
    public Task Metrics(int firstRound = 0, int lastRound = 0) =>
        Show(firstRound <= 0 ? "staff/ticket-metrics" :
            $"staff/ticket-metrics?fromRound={firstRound}&toRound={Math.Max(lastRound, firstRound)}", "Статистика обращений");

    [SlashCommand("action", "Работа с обращением")]
    public async Task Action(int id, TicketAction action, string text = "", bool confirmClose = false, string player = "")
    {
        if (id <= 0)
        {
            await RespondAsync("Укажи номер обращения из списка /nexus tickets.", ephemeral: true);
            return;
        }

        text = text.Trim();
        if (action == TicketAction.Assign && text.Length is 0 or > 80)
        {
            await RespondAsync("Для передачи укажи имя или Discord ID сотрудника до 80 символов.", ephemeral: true);
            return;
        }
        if (action is TicketAction.Close or TicketAction.Reopen && (!confirmClose || text.Length is 0 or > 500))
        {
            await RespondAsync("Для смены статуса укажи причину до 500 символов и подтверди действие. Это можно сделать в /nexus panel.", ephemeral: true);
            return;
        }

        if (text.Length > 1000 || text.Any(char.IsControl) ||
            action is TicketAction.Reply or TicketAction.Comment or TicketAction.Assign && text.Length == 0)
        {
            await RespondAsync("Для ответа, комментария или назначения укажи текст до 1000 символов в одну строку.", ephemeral: true);
            return;
        }


        await DeferAsync(ephemeral: true);
        try
        {
            var selector = player.Length == 0 ? "" : $"&player={Uri.EscapeDataString(player.Trim())}";
            var reply = await gateway.SendAsync(Context.User.Id, $"tickets/history?ticket={id}{selector}");
            if (reply.Status != HttpStatusCode.OK)
            {
                await Display(reply.Status, reply.Body, "Переписка", "tickets/history");
                return;
            }

            using var document = JsonDocument.Parse(reply.Body);
            var current = document.RootElement;
            if (!Field(current, "ticket", out var ticket) || ticket.ValueKind != JsonValueKind.Object ||
                !Guid.TryParse(NexusCards.Text(ticket, "player"), out var user) ||
                !Field(ticket, "id", out var ticketId) || !ticketId.TryGetInt32(out var currentId) || currentId != id ||
                !Field(current, "instance", out var instance) || !Field(current, "round", out var round))
            {
                await FollowupAsync("Состояние обращения изменилось. Обновите список.", ephemeral: true);
                return;
            }

            var payload = new
            {
                Instance = instance.GetGuid(), Round = round.GetInt32(), Id = id, Player = user,
                ExpectedVersion = NexusCards.Text(ticket, "version"),
                ExpectedActor = NexusCards.Text(current, "actorKey"),
                OperationId = new Guid((int) Context.Interaction.Id, (short) (Context.Interaction.Id >> 32),
                    (short) (Context.Interaction.Id >> 48), 0x52, 0x75, 0x43, 0x4d, 0x4e, 0x58, 0, 1),
                Action = action.ToString().ToLowerInvariant(), Text = text, Confirmed = confirmClose,
            };
            reply = await gateway.SendAsync(Context.User.Id, "tickets/action", payload);
            await Display(reply.Status, reply.Body, "Операция с обращением", "tickets/action");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            await FollowupAsync("Ответ шлюза не получен. Проверьте переписку перед повторной отправкой.", ephemeral: true);
        }
    }

    private Task Show(string path, string title, int page = 1, bool export = false)
    {
        var parts = path.Split('?', 2);
        var query = parts.ElementAtOrDefault(1) ?? "";
        return NexusInteractions.OpenAsync(Context.Interaction, gateway, notifications, new(parts[0], title, query, Page(page)), export);
    }


    private async Task Display(HttpStatusCode status, string body, string title, string route, string? denied = null)
    {
        if (status != HttpStatusCode.OK)
        {
            var message = NexusResponses.Describe(status, route, denied ?? NexusResponses.StaffAccessFor(route), body);
            await FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);
            return;
        }

        var card = new EmbedBuilder().WithTitle(title).WithDescription("Действие выполнено.").WithColor(new Color(0x458C73));
        await FollowupAsync(embed: card.Build(), ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    private static string TicketLookup(string value)
    {
        var selector = value.Trim();
        var number = selector.StartsWith('#') ? selector[1..] : selector;
        return int.TryParse(number, out var ticket) && ticket > 0
            ? $"ticket={ticket}"
            : $"player={Uri.EscapeDataString(selector)}";
    }


    private static int Page(int page) => Math.Clamp(page, 1, 200) - 1;

    private static bool Field(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            value = property.Value;
            return true;
        }

        value = default;
        return false;
    }

    public enum TicketAction
    {
        Claim, Release, Reply, Comment, Close, Reopen, Assign, Acknowledge,
    }
}

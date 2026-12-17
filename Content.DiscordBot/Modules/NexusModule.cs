using System.Net;
using System.Text;
using System.Text.Json;
using Discord;
using Discord.Interactions;

namespace Content.DiscordBot.Modules;

[Group("nexus", "Профиль и обращения RussianCM")]
public sealed class NexusModule(NexusGateway gateway, NexusSubscriptions notifications) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("subscribe", "Включить или отключить личные уведомления RuCM")]
    public async Task Subscribe(bool enabled, string role = "")
    {
        await DeferAsync(ephemeral: true);
        var status = await notifications.ConfigureAsync(Context.User.Id, enabled, role.Trim());
        await FollowupAsync(status, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("profile", "Показать ваш игровой профиль")]
    public async Task Profile(int page = 1)
    {
        await DeferAsync(ephemeral: true);
        try
        {
            var index = Page(page);
            var (status, body) = await gateway.SendAsync(Context.User.Id, $"profile/self?page={index}");
            if (status != HttpStatusCode.OK)
            {
                await Display(status, body, "Игровой профиль", "profile/self");
                return;
            }

            using var document = JsonDocument.Parse(body);
            var avatar = Context.User.GetAvatarUrl() ?? Context.User.GetDefaultAvatarUrl();
            var card = NexusProfileCard.Build(document.RootElement, index, avatar);
            await FollowupAsync(embed: card, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (JsonException)
        {
            await FollowupAsync("Не удалось прочитать данные игрового профиля.", ephemeral: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await FollowupAsync("Игровой сервис временно недоступен.", ephemeral: true);
        }
    }

    [SlashCommand("progress", "Проверить требования по игровому времени")]
    public Task Progress(string role) => Show($"profile/progress?role={Uri.EscapeDataString(role)}", "Требования роли");

    [SlashCommand("public", "Показать разрешённые публичные данные аккаунта")]
    public Task Public(string account) => Show($"profile/public?name={Uri.EscapeDataString(account)}", "Публичный профиль");

    [SlashCommand("staff-profile", "Показать административный профиль по имени, UUID или Discord ID")]
    public Task StaffProfile(string player, int page = 1) =>
        Show($"staff/profile?player={Uri.EscapeDataString(player)}&page={Page(page)}", "Административный профиль", Page(page) + 1);

    [SlashCommand("rounds", "Показать завершённые раунды с вашим участием")]
    public Task Rounds(int page = 1) => Show($"rounds/self?page={Page(page)}", "Завершённые раунды", Page(page) + 1);

    [SlashCommand("penalties", "Показать ваши игровые наказания")]
    public Task Penalties(int page = 1) => Show($"penalties/self?page={Page(page)}", "Ваши наказания", Page(page) + 1);

    [SlashCommand("staff-penalties", "Показать игровые наказания по имени, UUID или Discord ID")]
    public Task StaffPenalties(string player, int page = 1) =>
        Show($"staff/penalties?player={Uri.EscapeDataString(player)}&page={Page(page)}", "Игровые наказания", Page(page) + 1);

    [SlashCommand("moderate", "Изменить служебную заметку или наказание")]
    public async Task Moderate(string player, ModerationAction action, string reason, bool confirm, int id = 0,
        int minutes = 0, string role = "", string revision = "")
    {
        player = player.Trim();
        if (!confirm || player.Length == 0 || string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || minutes is < 0 or > 525600)
        {
            await RespondAsync("Укажи игровое имя, UUID или Discord ID, причину и подтверди действие. Максимальный срок — один год.", ephemeral: true);
            return;
        }

        Guid.TryParse(player, out var target);
        DateTimeOffset? noteRevision = null;
        if (!string.IsNullOrEmpty(revision))
        {
            if (!DateTimeOffset.TryParse(revision, out var parsedRevision))
            {
                await RespondAsync("Скопируйте дату последнего изменения или создания из записи заметки.", ephemeral: true);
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
                OperationId = new Guid((int) token, (short) (token >> 32), (short) (token >> 48),
                    0x52, 0x75, 0x43, 0x4d, 0x4e, 0x58, 0, 2),
                Action = action switch
                {
                    ModerationAction.AddNote => "add-note",
                    ModerationAction.EditNote => "edit-note",
                    ModerationAction.ArchiveNote => "archive-note",
                    ModerationAction.ServerBan => "server-ban",
                    ModerationAction.RoleBan => "role-ban",
                    ModerationAction.EditBan => "edit-ban",
                    _ => "pardon",
                },
                Reason = reason, Confirmed = confirm, Id = id, Role = role, Minutes = minutes, Revision = noteRevision,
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
    public Task Find(string query, int page = 1) => Show($"staff/find?q={Uri.EscapeDataString(query)}&page={Page(page)}", "Поиск аккаунтов", Page(page) + 1);

    [SlashCommand("notes", "Показать служебные заметки по имени, UUID или Discord ID")]
    public Task Notes(string player, int page = 1) =>
        Show($"staff/notes?player={Uri.EscapeDataString(player)}&page={Page(page)}", "Служебные заметки", Page(page) + 1);

    [SlashCommand("my-ticket", "Показать ваше обращение и ответы в текущем раунде")]
    public Task MyTicket(int page = 1, bool export = false) =>
        Show($"tickets/self?page={Page(page)}", "Ваше обращение", Page(page) + 1, export);

    [SlashCommand("tickets", "Показать обращения текущего раунда")]
    public Task Tickets(int page = 1) => Show($"tickets?page={Page(page)}", "Ахелпы", Page(page) + 1);

    [SlashCommand("ticket", "Открыть обращение по номеру или имени игрока")]
    public Task Ticket(string player, int page = 1, bool export = false) =>
        Show($"tickets/history?{TicketLookup(player)}&page={Page(page)}", "Переписка", Page(page) + 1, export);

    [SlashCommand("archive", "Показать сохранённую историю ахелпа")]
    public Task Archive(int round, int ticket, string player, int page = 1) =>
        Show($"tickets/archive?round={round}&ticket={ticket}&player={Uri.EscapeDataString(player)}&page={Page(page)}",
            "Архив обращения", Page(page) + 1);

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
        if (action is TicketAction.Close or TicketAction.Reopen && (!confirmClose || text.Length == 0))
        {
            await RespondAsync("Укажи причину и выбери confirmClose:true для закрытия или открытия обращения.", ephemeral: true);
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

    private async Task Show(string path, string title, int page = 1, bool export = false)
    {
        await DeferAsync(ephemeral: true);
        var route = path.Split('?', 2)[0];
        try
        {
            var (status, body) = await gateway.SendAsync(Context.User.Id, path);
            if (status != HttpStatusCode.OK)
            {
                await Display(status, body, title, route);
                return;
            }

            using var document = JsonDocument.Parse(body);
            var card = NexusCards.Build(route, title, document.RootElement, page);
            var components = NexusCards.BuildComponents(route, document.RootElement, Context.User.Id);
            if (export && route is "staff/logs" or "tickets/history" or "tickets/self")
            {
                var logs = route == "staff/logs";
                var text = logs ? NexusCards.LogExport(document.RootElement) : NexusCards.TranscriptExport(document.RootElement);
                if (text.Length != 0)
                {
                    await using var file = new MemoryStream(Encoding.UTF8.GetBytes(text));
                    await FollowupWithFileAsync(file, logs ? "nexus-logs.txt" : "nexus-ticket.txt", embed: card, ephemeral: true, allowedMentions: AllowedMentions.None);
                    return;
                }
            }

            await FollowupAsync(embed: card, components: components, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (JsonException)
        {
            Console.Error.WriteLine($"Nexus invalid response route={route} interaction={Context.Interaction.Id}");
            await FollowupAsync("Игровой сервер вернул неожиданный ответ. Сообщи оператору Nexus.", ephemeral: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await FollowupAsync("Игровой сервис временно недоступен.", ephemeral: true);
        }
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
        Claim, Release, Reply, Comment, Close, Reopen, Assign,
    }
}

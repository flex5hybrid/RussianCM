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
                await Display(status, body, "Игровой профиль");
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

    [SlashCommand("staff-profile", "Показать административный профиль по UUID")]
    public Task StaffProfile(string player, int page = 1) =>
        Show($"staff/profile?player={Uri.EscapeDataString(player)}&page={Page(page)}", "Административный профиль");

    [SlashCommand("rounds", "Показать завершённые раунды с вашим участием")]
    public Task Rounds(int page = 1) => Show($"rounds/self?page={Page(page)}", "Завершённые раунды");

    [SlashCommand("penalties", "Показать ваши игровые наказания")]
    public Task Penalties(int page = 1) => Show($"penalties/self?page={Page(page)}", "Ваши наказания");

    [SlashCommand("staff-penalties", "Показать игровые наказания по UUID игрока")]
    public Task StaffPenalties(string player, int page = 1) =>
        Show($"staff/penalties?player={Uri.EscapeDataString(player)}&page={Page(page)}", "Игровые наказания");

    [SlashCommand("moderate", "Изменить служебную заметку или наказание")]
    public async Task Moderate(string player, ModerationAction action, string reason, bool confirm, int id = 0,
        int minutes = 0, string role = "", string revision = "")
    {
        if (!confirm || !Guid.TryParse(player, out var target) || string.IsNullOrWhiteSpace(reason) || minutes < 0)
        {
            await RespondAsync("Укажите UUID, причину и явно подтвердите действие.", ephemeral: true);
            return;
        }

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
                await Display(response.Status, response.Body, "Модерация");
                return;
            }

            using var document = JsonDocument.Parse(response.Body);
            if (!Field(document.RootElement, "instance", out var instance))
                throw new JsonException("Missing Nexus instance.");

            var token = Context.Interaction.Id;
            var payload = new
            {
                Instance = instance.GetGuid(), Player = target,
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
            await Display(response.Status, response.Body, "Модерация", StaffAccess(action switch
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
    public Task Find(string query, int page = 1) => Show($"staff/find?q={Uri.EscapeDataString(query)}&page={Page(page)}", "Поиск аккаунтов");

    [SlashCommand("notes", "Показать служебные заметки по UUID игрока")]
    public Task Notes(string player, int page = 1) =>
        Show($"staff/notes?player={Uri.EscapeDataString(player)}&page={Page(page)}", "Служебные заметки");

    [SlashCommand("my-ticket", "Показать ваше обращение и ответы в текущем раунде")]
    public Task MyTicket(int page = 1) =>
        Show($"tickets/self?page={Page(page)}", "Ваше обращение");

    [SlashCommand("tickets", "Показать обращения текущего раунда")]
    public Task Tickets(int page = 1) => Show($"tickets?page={Page(page)}", "Ахелпы");

    [SlashCommand("ticket", "Показать переписку обращения по UUID игрока")]
    public Task Ticket(string player, int page = 1) =>
        Show($"tickets/history?player={Uri.EscapeDataString(player)}&page={Page(page)}", "Переписка");

    [SlashCommand("archive", "Показать сохранённую историю ахелпа")]
    public Task Archive(int round, int ticket, string player, int page = 1) =>
        Show($"tickets/archive?round={round}&ticket={ticket}&player={Uri.EscapeDataString(player)}&page={Page(page)}",
            "Архив обращения");

    [SlashCommand("logs", "Показать страницу игровых журналов раунда")]
    public Task Logs(int round, int before = 0)
    {
        var cursor = before > 0 ? $"&before={before}" : "";
        return Show($"staff/logs?round={round}{cursor}", "Игровые журналы");
    }

    [SlashCommand("metrics", "Показать статистику обращений текущего раунда")]
    public Task Metrics(int firstRound = 0, int lastRound = 0) =>
        Show(firstRound <= 0 ? "staff/ticket-metrics" :
            $"staff/ticket-metrics?fromRound={firstRound}&toRound={Math.Max(lastRound, firstRound)}", "Статистика обращений");

    [SlashCommand("action", "Работа с обращением")]
    public async Task Action(string player, int id, TicketAction action, string text = "", bool confirmClose = false)
    {
        if (!Guid.TryParse(player, out var user) || id <= 0 ||
            (action is TicketAction.Close or TicketAction.Reopen && (!confirmClose || string.IsNullOrWhiteSpace(text))))
        {
            await RespondAsync("Проверьте номер обращения и UUID игрока. Для закрытия укажите причину и подтвердите действие.", ephemeral: true);
            return;
        }

        await DeferAsync(ephemeral: true);
        try
        {
            var reply = await gateway.SendAsync(Context.User.Id, $"tickets/history?player={user:D}");
            if (reply.Status != HttpStatusCode.OK)
            {
                await Display(reply.Status, reply.Body, "Переписка", StaffAccess("Adminhelp"));
                return;
            }

            using var document = JsonDocument.Parse(reply.Body);
            var current = document.RootElement;
            if (!Field(current, "ticket", out var ticket) || ticket.ValueKind != JsonValueKind.Object ||
                !Field(ticket, "id", out var ticketId) || ticketId.GetInt32() != id ||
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
            await Display(reply.Status, reply.Body, "Операция с обращением", StaffAccess("Adminhelp"));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            await FollowupAsync("Ответ шлюза не получен. Проверьте переписку перед повторной отправкой.", ephemeral: true);
        }
    }

    private async Task Show(string path, string title)
    {
        await DeferAsync(ephemeral: true);
        try
        {
            var (status, body) = await gateway.SendAsync(Context.User.Id, path);
            await Display(status, body, title, StaffAccessForPath(path));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await FollowupAsync("Игровой сервис временно недоступен.", ephemeral: true);
        }
    }

    private async Task Display(HttpStatusCode status, string body, string title, string? denied = null)
    {
        if (status != HttpStatusCode.OK)
        {
            var message = status switch
            {
                HttpStatusCode.BadRequest => "Запрос не прошёл проверку.",
                HttpStatusCode.Forbidden => denied ?? "Нужны привязанный игровой аккаунт и доступ к этой операции.",
                HttpStatusCode.Conflict => "Обращение изменилось или действие сейчас недоступно.",
                HttpStatusCode.TooManyRequests => "Слишком много запросов. Повторите позже.",
                _ => "Игровой сервис временно недоступен.",
            };
            await FollowupAsync(message, ephemeral: true);
            return;
        }

        if (body.Length <= 1600 && !body.Contains("```", StringComparison.Ordinal))
        {
            await FollowupAsync($"{title}\n```json\n{body}\n```", ephemeral: true, allowedMentions: AllowedMentions.None);
            return;
        }

        await using var file = new MemoryStream(Encoding.UTF8.GetBytes(body));
        await FollowupWithFileAsync(file, "nexus.json", text: title, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    private static string? StaffAccessForPath(string path)
    {
        var route = path.Split('?', 2)[0];
        return route switch
        {
            "staff/find" or "staff/profile" or "staff/notes" => StaffAccess("ViewNotes"),
            "staff/penalties" => StaffAccess("Ban"),
            "staff/logs" => StaffAccess("Logs и Pii"),
            "staff/ticket-metrics" => StaffAccess("Adminhelp и Admin"),
            "tickets" or "tickets/history" or "tickets/archive" => StaffAccess("Adminhelp"),
            _ => null,
        };
    }

    private static string StaffAccess(string flags) =>
        $"Доступ определяется игровыми правами привязанного аккаунта. " + // RuCM changes
        $"Для этой команды нужны {flags}. Если использовали `deadmin`, восстановите права командой `readmin` в игре."; // RuCM changes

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

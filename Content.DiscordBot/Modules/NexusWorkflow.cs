using System.Net;
using System.Text.Json;
using Discord;

namespace Content.DiscordBot.Modules;

internal sealed record NexusResult(NexusPanel Panel, string? Status = null, string? File = null, string? FileName = null);

internal sealed class NexusWorkflow(Func<ulong, string, object?, Task<(HttpStatusCode Status, string Body)>> send,
    NexusSubscriptions? notifications = null)
{
    internal async Task<NexusResult> Run(ulong actor, NexusStep step, string avatar, bool export = false)
    {
        var view = step.View;
        string? done = null;
        var submitted = false;
        try
        {
            if (step.UsesForm)
                return new(NexusForms.Preview(step));

            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var session = await Get(actor, new("session", "Доступ"));
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
            var access = NexusAccess.Read(session);
            if (view.Route == "panel")
                view = access.Tickets ? NexusView.Queue() : NexusView.Profile;

            if (!Guid.TryParse(NexusCards.Text(session, "instance"), out var instance) || instance == Guid.Empty)
                throw new JsonException();
            if (view.Instance != null && instance != view.Instance)
                throw new NexusNotice("Сервер перезапущен. Открой актуальные данные.", NexusView.Home);
            var actorKey = NexusCards.Text(session, "actorKey") ?? NexusCards.Text(session, "dutyKey");
            if (view.ActorKey != null && view.ActorKey != actorKey)
                throw new NexusNotice("Привязка или права изменились. Открой личную панель заново.", NexusView.Home);
            view = view with { ActorKey = actorKey };
            if (view.Route == "status")
                return new(NexusStatus.Render(view, access, elapsed));
            if (view.Route.StartsWith("staff/", StringComparison.Ordinal) ||
                view.Route is "cases/self" or "penalties/self" or "profile/progress" or "profile/self" or "server/live")
                view = view with { Instance = instance };

            if (step.Writes)
            {
                var (path, body, result) = Mutation(step);
                submitted = true;
                var response = await send(actor, path, body);
                if (response.Status != HttpStatusCode.OK)
                {
                    if (path == "cases/action")
                        throw new NexusNotice(NexusCases.Error(response.Status, response.Body), view);
                    if (response.Status == HttpStatusCode.Conflict &&
                        (path == "tickets/self/reply" || path == "tickets/action" &&
                         step.Action is "reply" or "comment" && response.Body.Contains("ticket state changed", StringComparison.Ordinal)))
                    {
                        // A new message may have arrived while typing. Only offer the draft after reloading the same ticket.
                        var latest = await Get(actor, view with { Page = 0, Slice = 0 });
                        var updated = NexusWorkspace.Render(view with { Page = 0, Slice = 0 }, latest, access, avatar);
                        var fresh = updated.Options.Values.FirstOrDefault(o => o.Action == step.Action);
                        if (fresh != null && fresh.View.Ticket == view.Ticket)
                        {
                            updated.Button(4, "Мой черновик", fresh with { Text = step.Text }, ButtonStyle.Primary);
                            return new(updated, "Переписка изменилась. Текст не отправлен. Проверь новые сообщения и открой черновик.");
                        }
                        return new(updated, "Текст не отправлен. Статус обращения изменился.");
                    }
                    var denied = path == "staff/moderation" ? NexusResponses.StaffAccess(step.Penalty ? "Ban" : "EditNotes") : NexusResponses.StaffAccessFor(path);
                    throw new NexusNotice(NexusResponses.Describe(response.Status, path, denied, response.Body, step.Action), view);
                }

                done = result;
                if (path == "cases/action")
                    view = NexusCases.After(step, response.Body);
                if (path == "tickets/self/reply")
                {
                    var receipt = JsonSerializer.Deserialize<JsonElement>(response.Body);
                    done = NexusCards.Property(receipt, "staffOnline").ValueKind == JsonValueKind.True
                        ? "Сообщение сохранено в ахелпе. Ответ появится здесь."
                        : "Сообщение сохранено. Сейчас в игре нет доступных сотрудников. Проверь ответ до конца раунда.";
                    view = view with { Ticket = 0, Version = null };
                }
                if (step.Action == "add-note" && access.Profiles && view.Route != "staff/notes")
                    view = new("staff/notes", "Заметки", $"player={view.Player:D}", Back: view, Player: view.Player,
                        Account: view.Account, Instance: instance, ActorKey: actorKey);
                if (view.Selected == null)
                    view = view with { Page = 0, Slice = 0 };
            }

            NexusPreferences? prefs = null;
            if (notifications != null && view.Route is "alerts" or "tickets" or "profile/self" or "profile/progress"
                or "server/live" or "server/jobs" or "server/maps")
            {
                prefs = await notifications.PreferencesAsync(actor, NexusCards.Text(session, "watchKey"));
                if (step.Preference)
                {
                    done = await NexusAlerts.Apply(notifications, actor, step, access, prefs);
                    prefs = await notifications.PreferencesAsync(actor, NexusCards.Text(session, "watchKey"));
                }
            }
            if (view.Route == "alerts")
                return new(NexusAlerts.Render(view, access, prefs ?? new()), done);

            var payload = await Get(actor, view);
            var panel = NexusWorkspace.Render(view, payload, access, avatar, prefs);
            if (view.Route == "staff/penalties" && step.Action is "review-pardon" or "review-edit-ban")
            {
                var action = step.Action["review-".Length..];
                var matches = NexusCards.Property(payload, "penalties").EnumerateArray()
                    .Select((row, i) => (row, i)).Where(entry => NexusWorkspace.Int(entry.row, "id") == step.NoteId).ToArray();
                if (matches.Length != 1)
                    return new(panel, "Ничего не изменено. Найди нужное наказание в списке и открой его.");
                var list = view with { Slice = matches[0].i / 5 };
                var record = list with { Selected = new(step.NoteId, NexusCards.Text(matches[0].row, "kind") ?? ""), Back = list };
                var detail = NexusWorkspace.Render(record, payload, access, avatar);
                var edit = detail.Options.Values.FirstOrDefault(o => o.Action == action);
                if (edit == null)
                    return new(detail, "Эту запись изменить нельзя. Проверь её статус и игровые права.");
                // Keep the reason from the shortcut, but require a review of the reloaded, versioned record.
                return new(NexusForms.Preview(edit with { Text = step.Text, Minutes = step.Minutes }), "Проверь аккаунт и номер наказания. Изменения ещё не внесены.");
            }
            if (view.Route == "staff/logs" && view.Selected is { } selected && view.Player is { } player &&
                access is { Profiles: true, NotesWrite: true } && view.Query.Split('&').Contains($"player={player:D}"))
            {
                // A log can mention multiple people. Only the account selected before opening the journal is eligible.
                try
                {
                    var profile = await Get(actor, new("staff/profile", "Профиль игрока", $"player={player:D}", Back: view.Back));
                    if (Guid.TryParse(NexusCards.Text(profile, "player"), out var target) && target == player &&
                        NexusRecords.Can(profile, "notes", access.NotesWrite))
                    {
                        var note = $"{NexusLabels.RoundLabel(view.Round)}, событие №{selected.Id}. ";
                        panel.Button(1, "В заметку игрока", new(view with { Account = NexusCards.Text(profile, "account") }, "add-note", note));
                    }
                }
                catch (Exception ex) when (ex is NexusNotice or TaskCanceledException or HttpRequestException or JsonException)
                {
                    // Journal access is independent of permission to write a note about this particular player.
                    return new(panel, "Не удалось проверить доступ к заметкам игрока. Событие доступно для чтения.");
                }
            }
            if ((export || step.Action == "export") && view.Route is "staff/logs" or "tickets/self" or "tickets/history")
            {
                var logs = view.Route == "staff/logs";
                var text = logs ? NexusCards.LogExport(payload) :
                    NexusCards.TranscriptExport(payload, staff: view.Route == "tickets/history" && access.Tickets);
                return text.Length == 0 ? new(panel, "Нет записей для выгрузки.") :
                    new(panel, done, text, logs ? "nexus-logs.txt" : "nexus-ticket.txt");
            }

            return new(panel, done);
        }
        catch (NexusNotice ex)
        {
            return Error(ex.Message, ex.Recovery ?? view.Back ?? NexusView.Home, done);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine($"Nexus {view.Route} failed ({ex.GetType().Name})");
            return Error(submitted && done == null
                ? "Нет подтверждения от сервера. Проверь запись перед повторной отправкой."
                : "Не удалось обновить данные. Попробуй ещё раз.", view, done);
        }
    }

    private async Task<JsonElement> Get(ulong actor, NexusView view)
    {
        var (status, body) = await send(actor, view.Path, null);
        if (status != HttpStatusCode.OK)
        {
            var message = NexusResponses.Describe(status, view.Route, NexusResponses.StaffAccessFor(view.Route), body);
            throw new NexusNotice(message, status == HttpStatusCode.Forbidden ? NexusView.Home : view.Back);
        }
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    internal static NexusResult Error(string message, NexusView recovery, string? done = null)
    {
        var card = new EmbedBuilder().WithAuthor("RuCM Nexus")
            .WithTitle(done == null ? "Нужно проверить данные" : "Действие выполнено")
            .WithDescription(message).WithColor(new Color(0xD6A149)).Build();
        var panel = new NexusPanel(card);
        if (recovery != NexusView.Home)
            panel.Button(0, "Вернуться", new(recovery), ButtonStyle.Primary);
        panel.Button(0, "В начало", new(NexusView.Home));
        return new(panel, done);
    }

    internal static (string Path, object Body, string Done) Mutation(NexusStep step)
    {
        var view = step.View;
        if (step.Action.StartsWith("case-", StringComparison.Ordinal))
            return NexusCases.Mutation(step);
        if (step.Action == "player-reply")
        {
            if (!step.Confirm || view.Route != "tickets/self" || view.Instance == null || view.Round < 0 ||
                view.Ticket < 0 || string.IsNullOrWhiteSpace(view.ActorKey) || string.IsNullOrEmpty(view.Version) ||
                string.IsNullOrWhiteSpace(step.Text) || step.Text.Length > 1000 || step.Text.Any(char.IsControl))
                throw new NexusNotice("Проверь переписку и подтверди сообщение.", view);
            return ("tickets/self/reply", new
            {
                view.Instance, view.Round, Id = view.Ticket, ExpectedActor = view.ActorKey, ExpectedVersion = view.Version,
                OperationId = Guid.NewGuid(), step.Text,
            }, "Сообщение сохранено в игровом ахелпе.");
        }
        if (!step.Writes || view.Player is not { } player || player == Guid.Empty ||
            view.Instance is not { } instance || instance == Guid.Empty)
            throw new NexusNotice("Карточка устарела. Обнови данные.");

        if (step.NeedsDuration && step.Minutes is not (>= 0 and <= 525600) ||
            step.Action == "role-ban" && string.IsNullOrWhiteSpace(step.Role) ||
            step.Action is "pardon" or "edit-ban" && (step.NoteId <= 0 || step.Version == null) ||
            step.Action is "archive-note" or "edit-note" && (step.NoteId <= 0 || step.Revision == null))
            throw new NexusNotice("Запись изменилась. Проверь её перед подтверждением.", view);

        var done = step.Action switch
        {
            "acknowledge" => "Подтверждение добавлено в ахелп. Обращение у тебя в работе.",
            "claim" => "Обращение теперь у тебя в работе.",
            "release" => "Обращение возвращено в общую очередь.",
            "reply" => "Ответ добавлен в игровой ахелп.",
            "comment" => "Комментарий сохранён. Он виден только администрации.",
            "assign" => "Обращение передано.",
            "close" => "Обращение закрыто.",
            "reopen" => "Обращение снова открыто.",
            "add-note" => "Заметка добавлена.",
            "edit-note" => "Заметка обновлена.",
            "archive-note" => "Заметка в архиве.",
            "server-ban" => "Аккаунт заблокирован на сервере.",
            "role-ban" => "Доступ к роли ограничен.",
            "edit-ban" => "Наказание обновлено.",
            "pardon" => "Наказание снято.",
            _ => throw new NexusNotice("Действие недоступно."),
        };

        // Each stored choice can be consumed only once. The server independently deduplicates this operation.
        var operation = Guid.NewGuid();
        if (step.Penalty || step.Action is "add-note" or "edit-note" or "archive-note")
        {
            return ("staff/moderation", new
            {
                Instance = instance, Player = player, OperationId = operation, Action = step.Action,
                Reason = step.Text, Confirmed = step.Confirm, Id = step.NoteId, step.Revision,
                Minutes = step.Minutes ?? 0, step.Role, ExpectedVersion = step.Version, ExpectedActor = view.ActorKey,
            }, done);
        }
        if (view.Route != "tickets/history" || view.Ticket <= 0)
            throw new NexusNotice("Открой обращение заново.", NexusView.Queue());

        return ("tickets/action", new
        {
            Instance = instance, view.Round, Id = view.Ticket, Player = player, OperationId = operation,
            ExpectedVersion = view.Version, ExpectedActor = view.ActorKey,
            step.Action, step.Text, Confirmed = step.Confirm,
        }, done);
    }
}

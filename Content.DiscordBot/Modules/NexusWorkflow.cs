using System.Net;
using System.Text.Json;
using Discord;

namespace Content.DiscordBot.Modules;

internal sealed record NexusResult(NexusPanel Panel, string? Status = null, string? File = null, string? FileName = null);

internal sealed class NexusWorkflow(Func<ulong, string, object?, Task<(HttpStatusCode Status, string Body)>> send)
{
    internal async Task<NexusResult> Run(ulong actor, NexusStep step, string avatar, bool export = false)
    {
        var view = step.View;
        string? done = null;
        try
        {
            if (step.UsesForm)
                return new(NexusForms.Preview(step));

            if (step.Writes)
            {
                var (path, body, result) = Mutation(step);
                var response = await send(actor, path, body);
                if (response.Status != HttpStatusCode.OK)
                {
                    var denied = path == "staff/moderation" ? NexusResponses.StaffAccess("EditNotes") : NexusResponses.StaffAccessFor(path);
                    throw new NexusNotice(NexusResponses.Describe(response.Status, path, denied, response.Body, step.Action), view);
                }

                done = result;
                view = view with { Page = 0, Slice = 0 };
            }

            var session = await Get(actor, new("session", "Доступ"));
            var access = NexusAccess.Read(session);
            if (view.Route == "panel")
                view = access.Tickets ? NexusView.Queue() : NexusView.Profile;

            if (!Guid.TryParse(NexusCards.Text(session, "instance"), out var instance) || instance == Guid.Empty)
                throw new JsonException();
            if (view.Instance != null && instance != view.Instance)
                throw new NexusNotice("Сервер перезапущен. Открой актуальные данные.", NexusView.Home);
            if (view.Route.StartsWith("staff/", StringComparison.Ordinal))
                view = view with { Instance = instance };

            var payload = await Get(actor, view);
            var panel = NexusWorkspace.Render(view, payload, access, avatar);
            if ((export || step.Action == "export") && view.Route is "staff/logs" or "tickets/self" or "tickets/history")
            {
                var logs = view.Route == "staff/logs";
                var text = logs ? NexusCards.LogExport(payload) : NexusCards.TranscriptExport(payload);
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
            return Error(step.Writes && done == null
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
        if (!step.Writes || view.Player is not { } player || player == Guid.Empty ||
            view.Instance is not { } instance || instance == Guid.Empty)
            throw new NexusNotice("Карточка устарела. Обнови данные.");

        var done = step.Action switch
        {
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
            _ => throw new NexusNotice("Действие недоступно."),
        };

        // Each stored choice can be consumed only once. The server independently deduplicates this operation.
        var operation = Guid.NewGuid();
        if (step.Action is "add-note" or "edit-note" or "archive-note")
        {
            return ("staff/moderation", new
            {
                Instance = instance, Player = player, OperationId = operation, Action = step.Action,
                Reason = step.Text, Confirmed = step.Confirm, Id = step.NoteId, step.Revision,
            }, done);
        }
        if (view.Route != "tickets/history" || view.Ticket <= 0)
            throw new NexusNotice("Открой обращение заново.", NexusView.Queue());

        return ("tickets/action", new
        {
            Instance = instance, view.Round, Id = view.Ticket, Player = player, OperationId = operation,
            step.Action, step.Text, Confirmed = step.Confirm,
        }, done);
    }
}

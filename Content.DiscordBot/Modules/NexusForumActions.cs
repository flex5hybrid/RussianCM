using System.Net;
using System.Text.Json;
using Discord;

namespace Content.DiscordBot.Modules;

// Public controls carry an action only. Neither ticket nor actor is accepted from a Discord message.
internal sealed record NexusForumChoice(NexusResult Screen, NexusStep? Action = null);

internal sealed class NexusForumActions(Func<ulong, string, object?, Task<(HttpStatusCode Status, string Body)>> send)
{
    internal static bool IsForm(string action) => action is "reply" or "comment" or "assign" or "close" or "reopen";

    internal async Task<NexusForumChoice> PrepareAsync(ulong actor, NexusForumBinding binding, string action)
    {
        if (actor == 0 || binding.Ticket <= 0 || binding.Round < 0 || binding.Player == Guid.Empty ||
            binding.Instance == Guid.Empty || binding.Thread == 0 || binding.Header != binding.Thread ||
            !(IsForm(action) || action is "open" or "player" or "notes" or "penalties" or "logs"
                or "claim" or "acknowledge" or "release"))
            return Error("У этой кнопки нет действующего обращения.");

        var session = await send(actor, "session", null);
        if (session.Status != HttpStatusCode.OK)
            return Error(NexusResponses.Describe(session.Status, "session", null));
        var info = JsonSerializer.Deserialize<JsonElement>(session.Body);
        var rights = NexusAccess.Read(info);
        if (!rights.Tickets)
            return Error("Для работы с ахелпами нужен игровой флаг Adminhelp. Проверь «Мой доступ».");
        if (!Guid.TryParse(NexusCards.Text(info, "instance"), out var instance) || instance == Guid.Empty ||
            NexusCards.Text(info, "actorKey") is not { Length: > 0 } key)
            return Error("Не удалось проверить игровую привязку. Открой панель заново.");

        var player = binding.Player;
        var id = binding.Ticket;
        var round = binding.Round;
        var query = FormattableString.Invariant($"ticket={id}&player={player:D}");
        var back = new NexusView("tickets/archive", $"Архив обращения №{id}",
            FormattableString.Invariant($"round={round}&{query}"), Instance: instance, Round: round,
            Player: player, Ticket: id, ActorKey: key);
        NexusForumChoice Old()
        {
            var closed = new EmbedBuilder().WithAuthor("RuCM Nexus · Архив")
                .WithTitle($"Ахелп №{id} · {NexusLabels.RoundLabel(round)}")
                .WithDescription("Раунд закончился или игра перезапускалась. Из этого треда нельзя менять новое обращение.")
                .WithColor(new Color(0x8496AC)).Build();
            var panel = new NexusPanel(closed);
            if (round > 0)
                panel.Button(0, "История", new(back), ButtonStyle.Primary);
            AddPlayerTools(panel, back, rights);
            panel.Button(2, "Текущая очередь", new(NexusView.Queue()));
            return new(new(panel));
        }
        if (instance != binding.Instance)
            return Old();

        var view = new NexusView("tickets/history", $"Обращение №{id}", query, Instance: instance, Round: round,
            Player: player, Ticket: id, ActorKey: key);
        var response = await send(actor, view.Path, null);
        if (response.Status == HttpStatusCode.NotFound)
            return Old();
        if (response.Status != HttpStatusCode.OK)
            return Error(NexusResponses.Describe(response.Status, "tickets/history", NexusResponses.StaffAccess("Adminhelp")));

        var data = JsonSerializer.Deserialize<JsonElement>(response.Body);
        if (NexusCards.Text(data, "actorKey") != key)
            return Error("Привязка изменилась во время проверки. Открой панель заново.");
        if (!Guid.TryParse(NexusCards.Text(data, "instance"), out var current) || current != instance ||
            !NexusCards.Property(data, "round").TryGetInt32(out var currentRound) || currentRound != round)
            return Old();
        var ticket = NexusCards.Property(data, "ticket");
        if (NexusWorkspace.Int(ticket, "id") != id ||
            !Guid.TryParse(NexusCards.Text(ticket, "player"), out var owner) || owner != player ||
            NexusCards.Text(ticket, "version") is not { Length: > 0 })
            return Error("Не удалось сверить игрока и номер обращения. Обнови очередь.");

        // Use exactly the personal workspace's state machine, including the owner, CanAssign and CanAcknowledge.
        var screen = NexusWorkspace.Render(view, data, rights, "");
        var steps = screen.Options.Values;
        if (action == "open")
            return new(new(screen));

        var bound = steps.Select(s => s.View).FirstOrDefault(v => v.Route == "tickets/history" &&
            v.Ticket == id && v.Version != null && v.Selected == null) ?? view;
        var target = action switch
        {
            "player" when rights.Profiles => steps.FirstOrDefault(s => s.View.Route == "staff/profile"),
            "logs" when rights.Logs => steps.FirstOrDefault(s => s.View.Route == "staff/logs" && s.View.Query.Contains("from=")) ??
                steps.FirstOrDefault(s => s.View.Route == "staff/logs"),
            "notes" when rights.Profiles => PlayerTool("staff/notes", "Заметки", bound),
            "penalties" when rights.Penalties => PlayerTool("staff/penalties", "Наказания", bound),
            _ => steps.FirstOrDefault(s => s.Action == action && s.View.Route == "tickets/history" &&
                                           s.View.Player == player && s.View.Ticket == id && s.View.Version != null),
        };
        if (target != null)
            return new(new(screen), target);

        var message = action switch
        {
            "player" or "notes" => NexusResponses.StaffAccess("ViewNotes"),
            "penalties" => NexusResponses.StaffAccess("Ban"),
            "logs" => NexusResponses.StaffAccess("Logs + Pii"),
            "close" or "release" => "Закрыть или освободить обращение может тот, кто его взял. Проверь текущий статус.",
            "assign" => "Передавать обращение может ответственный или сотрудник с нужными полномочиями.",
            _ => "Состояние обращения изменилось. Ничего не отправлено. Доступные действия показаны ниже.",
        };
        return new(new(screen, message));
    }

    private static NexusStep PlayerTool(string route, string title, NexusView back) =>
        new(new(route, title, $"player={back.Player:D}", Instance: back.Instance, ActorKey: back.ActorKey,
            Player: back.Player, Account: back.Account, Back: back));

    private static void AddPlayerTools(NexusPanel panel, NexusView back, NexusAccess rights)
    {
        if (rights.Profiles)
        {
            panel.Button(1, "Профиль", PlayerTool("staff/profile", "Профиль игрока", back));
            panel.Button(1, "Заметки", PlayerTool("staff/notes", "Заметки", back));
        }
        if (rights.Penalties)
            panel.Button(1, "Наказания", PlayerTool("staff/penalties", "Наказания", back));
        if (rights.Logs && back.Round > 0)
            panel.Button(1, "События", new(new("staff/logs", "События игрока",
                $"player={back.Player:D}&round={back.Round}", Back: back, Player: back.Player, Round: back.Round,
                Instance: back.Instance, ActorKey: back.ActorKey)));
    }

    private static NexusForumChoice Error(string text) => new(NexusWorkflow.Error(text, NexusView.Home));
}

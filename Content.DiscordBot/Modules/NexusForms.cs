using System.Globalization;
using Discord;

namespace Content.DiscordBot.Modules;

internal static class NexusForms
{
    internal static Modal Create(NexusStep step, string option)
    {
        if (step.Action.StartsWith("case-", StringComparison.Ordinal))
            return NexusCases.Create(step, option);
        var builder = new ModalBuilder().WithCustomId("nxf:" + option[3..]);
        if (step.Action == "find")
            return builder.WithTitle("Поиск · заполни одно поле")
                .AddTextInput("Аккаунт или Discord", "text", placeholder: "Имя в игре, Discord ID или упоминание", maxLength: 80, required: false)
                .AddTextInput("Имя персонажа", "character", placeholder: "Имя и фамилия целиком", maxLength: 75, required: false)
                .AddTextInput("Участники раунда", "round", placeholder: "Номер раунда", maxLength: 10, required: false)
                .Build();

        if (step.Action == "log-search")
            return builder.WithTitle("Журнал событий")
                .AddTextInput("Слово или фраза", "text", maxLength: 80, required: false)
                .AddTextInput("Раунд", "round", maxLength: 10, required: false,
                    value: step.View.Round > 0 ? step.View.Round.ToString(CultureInfo.InvariantCulture) : null)
                .Build();

        if (step.Action == "metrics-range")
            return builder.WithTitle("Статистика · до 14 раундов")
                .AddTextInput("С раунда", "text", minLength: 1, maxLength: 10)
                .AddTextInput("По раунд включительно", "round", maxLength: 10, required: false)
                .Build();

        var (title, label, limit) = step.Action switch
        {
            "ticket-number" => ("Открыть обращение", "Номер в текущем раунде", 12),
            "player-reply" => ("Сообщение администрации", "Что случилось и где? Укажи детали", 1000),
            "project-search" => ("Поиск по разделу", "Слово или фраза", 80),
            "public-search" => ("Открытый профиль", "Точное имя игрового аккаунта", 64),
            "penalty-lookup" => ("Наказания игрока", "Имя аккаунта, UUID или Discord ID", 80),
            "role-search" => ("Найти должность", "Часть названия роли", 60),
            "reply" => ("Ответ игроку", "Игрок увидит этот текст", 1000),
            "comment" => ("Только для администрации", "Игрок не увидит комментарий", 1000),
            "assign" => ("Передача обращения", "Имя или Discord ID администратора", 80),
            "close" => ("Закрытие обращения", "Причина закрытия для игрока", 500),
            "reopen" => ("Открыть заново", "Причина повторного открытия", 500),
            "add-note" => ("Новая заметка", "Служебная заметка об игроке", 1000),
            "edit-note" => ("Изменить заметку", "Текст заметки", 1000),
            "archive-note" => ("В архив", "Причина архивации заметки", 1000),
            "server-ban" => ("Блокировка на сервере", "Причина блокировки", 1000),
            "role-ban" => ("Ограничение роли", "Причина ограничения", 1000),
            "edit-ban" => ("Изменение наказания", "Причина наказания", 1000),
            "pardon" => ("Снятие наказания", "Причина снятия", 1000),
            _ => throw new ArgumentOutOfRangeException(nameof(step)),
        };

        var id = step.NoteId > 0 ? step.NoteId : step.View.Ticket;
        if (id > 0)
            title += $" · №{id}";
        else if (step.RoleName != null || step.View.Account != null)
            title += " · " + NexusPanel.Limit(step.RoleName ?? step.View.Account, Math.Max(1, (42 - title.Length) / 2));
        builder.WithTitle(title).AddTextInput(label, "text",
            limit > 80 ? TextInputStyle.Paragraph : TextInputStyle.Short,
            minLength: 1, maxLength: limit, required: true, value: step.Text.Length == 0 ? null : step.Text);
        if (step.NeedsDuration)
            builder.AddTextInput("Срок с момента подтверждения", "duration", placeholder: "30 мин, 2 ч, 7 д или бессрочно",
                minLength: 2, maxLength: 24, required: true, value: step.Minutes == null ? null : Duration(step.Minutes.Value));
        return builder.Build();
    }

    private static int Positive(string value, string error, NexusView view)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
            throw new NexusNotice(error, view);
        return n;
    }

    internal static NexusStep Read(NexusStep step, string text, string character = "", string round = "", string duration = "")
    {
        if (step.Action.StartsWith("case-", StringComparison.Ordinal))
            return NexusCases.Read(step, text);
        text = text.Trim();
        character = character.Trim();
        round = round.Trim();
        var view = step.View;
        if (step.Action == "find")
        {
            if (new[] { text, character, round }.Count(s => s.Length > 0) != 1)
                throw new NexusNotice("Для поиска заполни одно поле.", view);
            if (character.Length > 0)
                text = "char:" + character;
            if (round.Length > 0)
                text = $"round:{Positive(round, "Укажи положительный номер раунда.", view)}";
        }

        if (step.Action == "ticket-number")
        {
            var id = Positive(text.TrimStart('#', '№').Trim(), "Укажи номер, например 42.", view);
            return new(new("tickets/history", "Обращение", $"ticket={id}", Ticket: id,
                Back: view, Instance: view.Instance, Round: view.Round, ActorKey: view.ActorKey));
        }
        if (step.Action == "metrics-range")
        {
            const string error = "Выбери от одного до 14 раундов подряд.";
            var first = Positive(text, error, view);
            var last = round.Length == 0 ? first : Positive(round, error, view);
            if (last < first || last == int.MaxValue || last - first >= 14)
                throw new NexusNotice(error, view);
            return new(view with { Query = $"fromRound={first}&toRound={last}" });
        }

        text = text.ReplaceLineEndings(" ").Replace('\t', ' ');
        var maxLength = step.Action switch
        {
            "find" or "assign" or "log-search" or "penalty-lookup" or "project-search" => 80,
            "role-search" => 60,
            "public-search" => 64,
            "close" or "reopen" => 500,
            _ => 1000,
        };
        if (text.Length == 0 && step.Action != "log-search" || text.Any(char.IsControl) || text.Length > maxLength)
            throw new NexusNotice($"Введи текст до {maxLength} символов.", view);

        if (step.Action == "find")
            return new(new("staff/find", "Результаты поиска", "q=" + Uri.EscapeDataString(text),
                Back: view.Route == "staff/find" ? view.Back : view, ActorKey: view.ActorKey, Instance: view.Instance));
        if (step.Action == "log-search")
            return new(NexusLogs.Search(view, text, round));
        if (step.Action == "penalty-lookup")
            return new(new("staff/penalties", "Наказания", "player=" + Uri.EscapeDataString(text),
                Back: view, Instance: view.Instance, ActorKey: view.ActorKey));
        if (step.Action == "role-search")
        {
            var prefix = view.Query.StartsWith("whitelist=true", StringComparison.Ordinal) ? "whitelist=true&" : "";
            return new(view with { Query = prefix + "q=" + Uri.EscapeDataString(text), Page = 0, Slice = 0 });
        }
        if (step.Action == "public-search")
            return new(new("profile/public", "Открытый профиль", "name=" + Uri.EscapeDataString(text),
                Back: view.Route == "profile/public" ? view.Back ?? NexusView.Profile : view));
        if (step.Action == "project-search")
            return new(view with { Query = view.Query.Split('&')[0] + "&q=" + Uri.EscapeDataString(text), Page = 0 });

        return step with { Text = text, Minutes = step.NeedsDuration ? ParseDuration(duration, view) : null };
    }

    internal static int ParseDuration(string input, NexusView view)
    {
        const string error = "Укажи срок с единицей времени, например 30 мин, 2 ч или 7 д. Максимум — 365 дней. Для постоянной блокировки введи «бессрочно».";
        var value = input.Trim().ToLowerInvariant();
        if (value == "бессрочно")
            return 0;
        var index = 0;
        while (index < value.Length && char.IsAsciiDigit(value[index]))
            index++;
        var amount = Positive(value[..index], error, view);
        var multiplier = value[index..].Trim() switch
        {
            "м" or "мин" or "m" or "минут" or "минуты" or "минута" => 1,
            "ч" or "h" or "час" or "часа" or "часов" => 60,
            "д" or "d" or "день" or "дня" or "дней" or "сутки" or "суток" => 1440,
            _ => throw new NexusNotice(error, view),
        };
        if (amount > 525600 / multiplier)
            throw new NexusNotice(error, view);
        return amount * multiplier;
    }

    internal static string Duration(int minutes) => minutes switch
    {
        0 => "бессрочно",
        _ when minutes % 1440 == 0 => $"{minutes / 1440} д",
        _ when minutes % 60 == 0 => $"{minutes / 60} ч",
        _ => $"{minutes} мин",
    };

    internal static NexusPanel Preview(NexusStep step)
    {
        if (step.Action.StartsWith("case-", StringComparison.Ordinal))
            return NexusCases.Preview(step);
        var view = step.View;
        var (title, action, scope) = step.Action switch
        {
            "reply" when view.Online == false => ("Ответ игроку вне игры", "Отправить игроку", "Игрок вне игры. Текст будет доступен в «Моём ахелпе» до конца раунда."),
            "player-reply" => ("Сообщение администрации", "Отправить", "Сообщение увидят сотрудники, работающие с ахелпами. Не отправляй пароли и личные данные."),
            "reply" => ("Ответ игроку", "Отправить игроку", "Сообщение попадёт в игровой ахелп."),
            "comment" => ("Служебный комментарий", "Сохранить для админов", "Только для администрации. Игрок этот комментарий не увидит."),
            "close" => ("Закрытие обращения", "Закрыть обращение", "Игрок увидит причину закрытия."),
            "reopen" => ("Возврат в очередь", "Открыть заново", "Обращение снова будет свободным."),
            "assign" => ("Назначение сотрудника", "Передать", "Новый ответственный указан ниже."),
            "add-note" => ("Новая служебная заметка", "Сохранить", "Заметка будет добавлена к аккаунту."),
            "edit-note" => ($"Изменение заметки №{step.NoteId}", "Заменить текст", "Этот текст заменит предыдущий."),
            "archive-note" => ($"Архивация заметки №{step.NoteId}", "В архив", "Заметка исчезнет из активных."),
            "server-ban" => ("Блокировка на сервере", "Заблокировать", "Только выбранный игровой аккаунт."),
            "role-ban" => ("Ограничение роли", "Ограничить роль", $"Роль «**{NexusLabels.SafeText(step.RoleName, 100)}**»."),
            "edit-ban" => ($"Изменить наказание №{step.NoteId}", "Изменить", "Срок отсчитывается заново с момента подтверждения."),
            "pardon" => ($"Снять наказание №{step.NoteId}", "Снять наказание", "Ограничение для этого аккаунта будет снято."),
            _ => throw new ArgumentOutOfRangeException(nameof(step)),
        };
        var target = step.Action == "player-reply" ? "Мой ахелп" : NexusLabels.SafeText(view.Account, 65);
        if (view.Ticket > 0)
            target += $" · №{view.Ticket} · {NexusLabels.RoundLabel(view.Round)}";
        if (step.ExistingPenalty is { } current)
            scope = $"{current}\n\n{scope}";
        if (step.Minutes is { } minutes)
            scope += $"\nСрок **{Duration(minutes)}**";
        var destructive = step.Penalty || step.Action is "close" or "archive-note" or "edit-note";
        var card = new EmbedBuilder().WithAuthor("RuCM Nexus · Проверь перед отправкой")
            .WithTitle(title)
            .WithDescription($"**{target}**\n{scope}\n\n{NexusLabels.SafeText(step.Text, 3000)}")
            .WithColor(new Color(destructive ? 0xD1574Cu : step.Action == "reply" ? 0x3574D4u : 0xD6A149u))
            .WithFooter("Подтверждение действует 2 минуты").Build();
        var panel = new NexusPanel(card);
        panel.Button(0, action, step with { Confirm = true }, destructive ? ButtonStyle.Danger : ButtonStyle.Primary);
        panel.Button(0, "Исправить", step);
        panel.Button(0, "Отмена", new(view));
        return panel;
    }
}

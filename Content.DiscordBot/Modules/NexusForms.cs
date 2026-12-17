using Discord;

namespace Content.DiscordBot.Modules;

internal static class NexusForms
{
    internal static Modal Create(NexusStep step, string option)
    {
        var builder = new ModalBuilder().WithCustomId("nxf:" + option[3..]);
        if (step.Action == "find")
            return builder.WithTitle("Поиск · заполни одно поле")
                .AddTextInput("Аккаунт или Discord", "text", placeholder: "Имя в игре, Discord ID или упоминание", maxLength: 80, required: false)
                .AddTextInput("Имя персонажа", "character", placeholder: "Имя и фамилия целиком", maxLength: 75, required: false)
                .AddTextInput("Участники раунда", "round", placeholder: "Номер раунда", maxLength: 10, required: false)
                .Build();

        var (title, label, limit) = step.Action switch
        {
            "log-search" => ("Поиск в журнале", "Слово или фраза", 80),
            "reply" => ("Ответ игроку", "Игрок увидит этот текст", 1000),
            "comment" => ("Только для администрации", "Игрок не увидит комментарий", 1000),
            "assign" => ("Передача обращения", "Имя или Discord ID администратора", 80),
            "close" => ("Закрытие обращения", "Причина закрытия для игрока", 500),
            "reopen" => ("Открыть заново", "Причина повторного открытия", 500),
            "add-note" => ("Новая заметка", "Служебная заметка об игроке", 1000),
            "edit-note" => ("Изменить заметку", "Новый текст целиком", 1000),
            "archive-note" => ("В архив", "Причина архивации заметки", 1000),
            _ => throw new ArgumentOutOfRangeException(nameof(step)),
        };
        var id = step.NoteId > 0 ? step.NoteId : step.View.Ticket;
        if (id > 0)
            title += $" · №{id}";
        return builder.WithTitle(title).AddTextInput(label, "text",
            limit > 80 ? TextInputStyle.Paragraph : TextInputStyle.Short,
            minLength: 1, maxLength: limit, required: true, value: step.Text.Length == 0 ? null : step.Text).Build();
    }

    internal static NexusStep Read(NexusStep step, string text, string character = "", string round = "")
    {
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
            {
                if (!int.TryParse(round, out var number) || number <= 0)
                    throw new NexusNotice("Укажи положительный номер раунда.", view);
                text = $"round:{number}";
            }
        }

        // Game chat and notes only accept a single line. Preview exactly what will be submitted.
        text = text.ReplaceLineEndings(" ").Replace('\t', ' ');
        var maxLength = step.Action switch
        {
            "find" or "assign" or "log-search" => 80,
            "close" or "reopen" => 500,
            _ => 1000,
        };
        if (text.Length == 0 || text.Any(char.IsControl) || text.Length > maxLength)
            throw new NexusNotice($"Введи текст до {maxLength} символов.", view);

        if (step.Action == "find")
            return new(new("staff/find", "Результаты поиска", "q=" + Uri.EscapeDataString(text),
                Back: view.Route == "staff/find" ? view.Back : view));
        if (step.Action == "log-search")
        {
            return new(view with { Query = $"{NexusWorkspace.LogScope(view)}&text={Uri.EscapeDataString(text)}",
                Cursors = null, Title = "Журнал · " + NexusPanel.Limit(text, 40) });
        }

        return step with { Text = text };
    }

    internal static NexusPanel Preview(NexusStep step)
    {
        var (title, action, scope) = step.Action switch
        {
            "reply" => ("Ответ игроку", "Отправить игроку", "Сообщение попадёт в игровой ахелп."),
            "comment" => ("Внутренний комментарий", "Только админам", "Текст увидят только сотрудники."),
            "close" => ("Закрытие обращения", "Закрыть обращение", "Игрок увидит причину закрытия."),
            "reopen" => ("Возврат в очередь", "Открыть заново", "Обращение снова будет свободным."),
            "assign" => ("Назначение сотрудника", "Передать", "Новый ответственный указан ниже."),
            "add-note" => ("Новая служебная заметка", "Сохранить", "Заметка будет добавлена к аккаунту."),
            "edit-note" => ($"Изменение заметки №{step.NoteId}", "Заменить текст", "Этот текст заменит предыдущий."),
            "archive-note" => ($"Архивация заметки №{step.NoteId}", "В архив", "Заметка исчезнет из активных."),
            _ => throw new ArgumentOutOfRangeException(nameof(step)),
        };
        var view = step.View;
        var target = NexusLabels.SafeText(view.Account, 65);
        if (view.Ticket > 0)
            target += $" · №{view.Ticket} · раунд {view.Round}";
        var destructive = step.Action is "close" or "archive-note";
        var card = new EmbedBuilder().WithAuthor("RuCM Nexus · Проверь перед отправкой")
            .WithTitle(title)
            .WithDescription($"**{target}**\n{scope}\n\n{NexusLabels.SafeText(step.Text, 3000)}")
            .WithColor(new Color(destructive ? 0xD1574Cu : 0xD6A149u))
            .WithFooter("Подтверждение действует 2 минуты").Build();
        var panel = new NexusPanel(card);
        panel.Button(0, action, step with { Confirm = true }, destructive ? ButtonStyle.Danger : ButtonStyle.Primary);
        panel.Button(0, "Исправить", step);
        panel.Button(0, "Отмена", new(view));
        return panel;
    }
}

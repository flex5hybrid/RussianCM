using System.Globalization;
using System.Net;
using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusCards;
using static Content.DiscordBot.Modules.NexusLabels;
using static Content.DiscordBot.Modules.NexusWorkspace;

namespace Content.DiscordBot.Modules;

internal static class NexusCases
{
    private const string RoleScope = "Допуск добавляет должность в твой вайтлист. " +
        "Игра отдельно проверяет наигранное время, ограничения и требования к персонажу.";
    private const string GovforScope = "Во «Восстании» для GOVFOR нужны зачёты и допуск инструктора. " +
        "Открой «Личное дело» в лобби и проверь, что осталось пройти.";

    internal static NexusView List(NexusView view, bool staff) =>
        new(staff ? "staff/cases" : "cases/self", staff ? "Заявки игроков" : "Мои заявки",
            staff ? "filter=open" : "filter=all", Back: view, Instance: view.Instance, ActorKey: view.ActorKey);

    private static NexusView Open(NexusView list, int id) =>
        list with { Query = $"id={id}", Page = 0, Slice = 0, Back = list, Selected = new(id, "case") };

    internal static void RoleButton(NexusPanel panel, NexusView view, JsonElement data, int row)
    {
        if (view.Route != "profile/progress" || !Flag(data, "canApply") ||
            !Flag(data, "whitelisted") || !Flag(data, "whitelistEnabled") ||
            Property(data, "hasAccess").ValueKind != JsonValueKind.False || Text(data, "roleId") is not { Length: > 0 } role)
            return;
        panel.Button(row, "Подать заявку на допуск", new(view, "case-role", Role: role,
            RoleName: Text(data, "role") ?? Tracker(role), GovforTraining: Flag(data, "govforTraining")), ButtonStyle.Primary);
    }

    internal static void AppealButton(NexusPanel panel, NexusView view, JsonElement record, int row)
    {
        var id = Int(record, "id");
        if (view.Route != "penalties/self" || id <= 0 || view.Selected?.Id != id || !Flag(record, "active") ||
            Flag(record, "revoked"))
            return;

        var kind = Text(record, "kind") == "Role" ? "Ограничение роли" : "Блокировка на сервере";
        panel.Button(row, "Обжаловать в Nexus", new(view, "case-appeal", NoteId: id,
            RoleName: $"{kind} №{id}"), ButtonStyle.Primary);
    }

    private static bool Flag(JsonElement data, string name) => Property(data, name).ValueKind == JsonValueKind.True;

    private static string State(string? status) => status switch
    {
        "open" => "На рассмотрении",
        "approved" => "Одобрено · ждёт исполнения",
        "applying" => "Исполнение нужно проверить",
        "applied" => "Исполнено",
        "expired" => "Срок наказания истёк",
        "available" => "Условия вайтлиста уже выполнены",
        "rejected" => "Отклонено",
        "withdrawn" => "Отозвано",
        _ => "Статус неизвестен",
    };

    private static string Stamp(JsonElement data, string name) =>
        DateTimeOffset.TryParse(Text(data, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? $" · <t:{date.ToUnixTimeSeconds()}:f>" : "";

    internal static NexusPanel Render(NexusView view, JsonElement data, NexusAccess rights)
    {
        var staff = view.Route == "staff/cases";
        if (staff && !rights.Penalties)
            throw new NexusNotice("Для разбора заявок нужны права на наказания и допуски.", NexusView.Home);
        if (!Guid.TryParse(Text(data, "instance"), out var instance) || instance == Guid.Empty ||
            view.Instance != null && view.Instance != instance)
            throw new NexusNotice("Игровой сервер перезапустился. Открой список заново.", NexusView.Home);

        view = view with { Instance = instance };
        var cases = Property(data, "cases");
        if (cases.ValueKind != JsonValueKind.Array)
            throw new JsonException();
        var card = new EmbedBuilder().WithAuthor(staff ? "RuCM Nexus · Разбор заявок" : "RuCM Nexus · Мои заявки")
            .WithColor(new Color(0x28A99C));
        if (view.Selected is { } selection)
        {
            if (cases.GetArrayLength() != 1 || Int(cases[0], "id") != selection.Id)
                throw new NexusNotice("Заявка недоступна. Обнови список.", view.Back);
            return Detail(card, view, data, cases[0], staff, rights);
        }

        var entries = new List<(string, NexusStep)>();
        foreach (var item in cases.EnumerateArray().Take(5))
        {
            var id = Int(item, "id");
            if (id <= 0)
                throw new JsonException();
            var label = $"№{id} · {Text(item, "subject")}";
            var account = staff ? $"{SafeText(Text(item, "account"), 48)} · " : "";
            card.AddField(SafeText(label, 120), account + State(Text(item, "status")) + Stamp(item, "updated"));
            entries.Add((label, new(Open(view, id))));
        }
        card.WithTitle(view.Title);
        if (!staff && view.Page == 0)
            card.WithDescription("**Роли по заявке** · Выбери должность и расскажи о своём опыте.\n" +
                "**Мои наказания** · Открой действующую запись и объясни, что нужно пересмотреть.\n" +
                "Ответы появятся здесь.");
        else if (entries.Count == 0)
            card.WithDescription("В этой группе нет заявок.");
        if (entries.Count > 0)
            card.WithFooter($"Последние изменения сверху · Стр. {view.Page + 1}");

        var panel = new NexusPanel(card.Build());
        if (staff)
        {
            foreach (var (filter, label) in new[] { ("open", "Открытые"), ("approved", "К исполнению"), ("closed", "Закрытые") })
            {
                var query = $"filter={filter}";
                panel.Button(0, label, new(view with { Query = query, Page = 0 }),
                    view.Query == query ? ButtonStyle.Primary : ButtonStyle.Secondary);
            }
        }
        else
        {
            panel.Button(0, "Роли по заявке", new(new("profile/roles", "Роли с допуском", "whitelist=true",
                Back: view, Instance: instance, ActorKey: view.ActorKey)), ButtonStyle.Primary);
            panel.Button(0, "Мои наказания", new(new("penalties/self", "Мои наказания",
                Back: view, Instance: instance, ActorKey: view.ActorKey)));
        }

        panel.Menu(1, "Открыть заявку", entries);
        if (view.Page > 0)
            panel.Button(2, "← Новее", new(view with { Page = view.Page - 1 }));
        if (Flag(data, "more"))
            panel.Button(2, "Старее →", new(view with { Page = view.Page + 1 }));
        panel.Button(3, "Вернуться", new(view.Back ?? NexusView.Home));
        panel.Button(3, "Обновить", new(view));
        return panel;
    }

    private static NexusPanel Detail(EmbedBuilder card, NexusView view, JsonElement data, JsonElement entry,
        bool staff, NexusAccess rights)
    {
        var id = Int(entry, "id");
        var version = Int(entry, "version");
        var subject = Text(entry, "subject");
        var status = Text(entry, "status");
        var role = Text(entry, "kind") == "role";
        var reviewer = staff && Flag(data, "review");
        var history = Property(entry, "history");
        if (history.ValueKind != JsonValueKind.Array || version <= 0)
            throw new JsonException();
        var account = staff ? SafeText(Text(entry, "account"), 58) + " · " : "";
        card.WithTitle($"{(role ? "Допуск" : "Апелляция")} №{id} · {SafeText(subject, 120)}")
            .WithDescription(account + "**" + State(status) + "**");
        if (!staff && role && status is not ("withdrawn" or "rejected"))
            card.AddField("Что даёт допуск", RoleScope + (Flag(entry, "govforTraining") ? "\n" + GovforScope : ""));
        if (!staff && !role && status == "open")
            card.AddField("Пока идёт разбор", "Подача апелляции не приостанавливает наказание.");
        if (status is "approved" or "applying")
        {
            card.WithColor(new Color(0xE2A344));
            var guidance = !reviewer ? "Изменение игровых данных пока не подтверждено."
                : Flag(data, "verify") ? "Ограничение больше не действует. Нажми «Проверить исполнение», чтобы сверить запись и закрыть заявку."
                : status == "applying" ? "Сначала проверь результат. Если запись не изменилась, сверь её в игре перед ручным исполнением."
                : !Flag(entry, "canApply") ? "Сверь запись в игре. После ручного исполнения нажми «Проверить исполнение»."
                : role ? "Для внесения в вайтлист нажми «Выдать допуск»." : "Для отмены действующего ограничения нажми «Снять наказание».";
            card.AddField("Решение и исполнение", guidance);
        }
        if (staff && Text(data, "reason") is { Length: > 0 } reason)
            card.AddField("Причина наказания", SafeText(reason, 380));

        var count = history.GetArrayLength();
        var slice = Math.Clamp(view.Slice, 0, Math.Max(0, count - 1) / 2);
        view = view with { Slice = slice, Account = staff ? Text(entry, "account") : null,
            Selected = new(id, role ? "role" : "appeal") };
        foreach (var line in history.EnumerateArray().Skip(slice * 2).Take(2))
        {
            var action = Text(line, "action");
            var label = action switch
            {
                "case-role" or "case-appeal" or "case-comment" => "Игрок",
                "case-answer" => "Администрация",
                "case-approve" => "Одобрено",
                "case-reject" => "Отклонено",
                "case-withdraw" => "Заявка отозвана",
                "case-apply" => "Запрошено исполнение",
                "case-check" => "Исполнение проверено",
                "applied" => "Изменение подтверждено",
                "failed" => "Изменение не подтверждено",
                _ => "Событие",
            };
            var text = action switch
            {
                "applied" => role ? "Допуск выдан. Прочие требования роли остаются в силе." : "Наказание снято.",
                "failed" => "Проверь запись в игре.",
                _ => SafeText(Text(line, "text"), 2020),
            };
            var limit = Math.Min(1000, text.Length);
            if (char.IsHighSurrogate(text[limit - 1]))
                limit--;
            card.AddField(label + Stamp(line, "time"), text[..limit]);
            if (limit < text.Length)
                card.AddField("Продолжение", text[limit..]);
        }
        card.WithFooter($"Сначала новые сообщения · Стр. {slice + 1} из {Math.Max(1, (count + 1) / 2)}");
        var panel = new NexusPanel(card.Build());
        NexusStep Action(string action) => new(view, action, NoteId: id, RoleName: subject,
            Version: version.ToString(CultureInfo.InvariantCulture));
        if (status == "open" && (reviewer || !staff))
        {
            if (version < 60)
                panel.Button(0, staff ? "Ответить" : "Дополнить", Action(staff ? "case-answer" : "case-comment"), ButtonStyle.Primary);
            if (staff)
            {
                panel.Button(0, "Одобрить", Action("case-approve"), ButtonStyle.Success);
                panel.Button(0, "Отклонить", Action("case-reject"), ButtonStyle.Danger);
            }
            else
                panel.Button(0, "Отозвать", Action("case-withdraw"));
        }
        if (reviewer && status is "approved" or "applying")
        {
            if (status == "approved" && Flag(entry, "canApply") && version < 90)
                panel.Button(0, role ? "Выдать допуск" : "Снять наказание", Action("case-apply"), ButtonStyle.Danger);
            panel.Button(0, "Проверить исполнение", Action("case-check"));
        }
        if (staff && Guid.TryParse(Text(entry, "player"), out var player))
        {
            var route = rights.Profiles ? "staff/profile" : "staff/penalties";
            panel.Button(1, rights.Profiles ? "Профиль игрока" : "Наказания игрока",
                new(new(route, "Игрок", $"player={player:D}", Back: view, Instance: view.Instance,
                    Player: player, ActorKey: view.ActorKey, Account: view.Account)));
        }
        if (slice > 0)
            panel.Button(2, "← Новее", new(view with { Slice = slice - 1 }));
        if ((slice + 1) * 2 < count)
            panel.Button(2, "Старее →", new(view with { Slice = slice + 1 }));
        panel.Button(3, "К заявкам", new(view.Back ?? NexusView.Home));
        panel.Button(3, "Обновить", new(view with { Slice = 0 }));
        return panel;
    }

    private static (string Title, string Prompt, string Confirm) Labels(string action) => action switch
    {
        "case-role" => ("Заявка на допуск", "Опыт и причина выбора роли", "Подать заявку"),
        "case-appeal" => ("Апелляция", "С чем не согласен и что нужно проверить?", "Подать апелляцию"),
        "case-answer" => ("Ответ игроку", "Игрок увидит этот текст", "Отправить"),
        "case-comment" => ("Дополнение к заявке", "Что ещё важно для рассмотрения?", "Дополнить"),
        "case-approve" => ("Одобрение заявки", "Обоснование решения для игрока", "Одобрить"),
        "case-reject" => ("Отказ по заявке", "Объясни причину игроку", "Отклонить"),
        "case-apply" => ("Исполнение решения", "Комментарий для игрока", "Применить в игре"),
        "case-check" => ("Проверка исполнения", "Что изменилось в игре?", "Проверить"),
        "case-withdraw" => ("Отзыв заявки", "Причина отзыва", "Отозвать"),
        _ => throw new NexusNotice("Действие недоступно."),
    };

    internal static Modal Create(NexusStep step, string option)
    {
        var (title, prompt, _) = Labels(step.Action);
        if (step.NoteId > 0)
            title += $" · №{step.NoteId}";
        else if (step.RoleName != null)
            title += " · " + NexusPanel.Limit(step.RoleName, (42 - title.Length) / 2);
        var hint = step.Action switch
        {
            "case-role" when step.GovforTraining => "Опиши опыт на GOVFOR и пройденное обучение. Зачёты можно посмотреть в лобби в личном деле.",
            "case-role" => "Где играл, какие обязанности выполнял и почему выбрал эту должность?",
            "case-appeal" => "Укажи раунд или время, опиши эпизод и поясни, что стоит перепроверить.",
            _ => null,
        };
        return new ModalBuilder().WithCustomId("nxf:" + option[3..]).WithTitle(title)
            .AddTextInput(prompt, "text", TextInputStyle.Paragraph, placeholder: hint, minLength: 1, maxLength: 1000,
                value: step.Text.Length == 0 ? null : step.Text).Build();
    }

    internal static NexusStep Read(NexusStep step, string text)
    {
        text = text.ReplaceLineEndings(" ").Replace('\t', ' ').Trim();
        if (text.Length is 0 or > 1000 || text.Any(char.IsControl))
            throw new NexusNotice("Введи текст до 1000 символов.", step.View);
        return step with { Text = text };
    }

    internal static NexusPanel Preview(NexusStep step)
    {
        var (title, _, label) = Labels(step.Action);
        var heading = step.View.Account is { } name ? SafeText(name, 70) + " · " : "";
        var warning = step.Action switch
        {
            "case-role" => RoleScope + " После одобрения сотрудник отдельно выдаст допуск." +
                (step.GovforTraining ? "\n" + GovforScope : ""),
            "case-appeal" => "Сотрудники увидят твоё объяснение. После одобрения снятие наказания потребует отдельного действия.",
            "case-approve" => "Решение будет записано. Изменение в игре потребует отдельного подтверждения.",
            "case-apply" when step.View.Selected?.Kind == "role" =>
                "Игрок получит допуск к этой роли. Остальные требования роли сохранятся. Игрок увидит комментарий.",
            "case-apply" => "Указанное наказание будет снято. Игрок увидит комментарий.",
            "case-check" => "Проверка закроет заявку, если допуск уже есть, наказание снято или его срок истёк. " +
                "Игровая запись останется без изменений. Игрок увидит комментарий.",
            _ => "Текст увидят игрок и сотрудники, рассматривающие заявку.",
        };
        var card = new EmbedBuilder().WithAuthor("RuCM Nexus · Проверь перед отправкой").WithTitle(title)
            .WithColor(new Color(0xE2A344)).WithDescription(
                $"**{heading}{SafeText(step.RoleName, 120)}**\n{warning}\n\n{SafeText(step.Text, 2020)}")
            .WithFooter("Подтверждение действует 2 минуты").Build();
        var panel = new NexusPanel(card);
        panel.Button(0, label, step with { Confirm = true }, step.Action is "case-apply" or "case-reject" or "case-withdraw"
            ? ButtonStyle.Danger : ButtonStyle.Primary);
        panel.Button(0, "Исправить", step);
        panel.Button(0, "Отмена", new(step.View));
        return panel;
    }

    internal static (string Path, object Body, string Done) Mutation(NexusStep step)
    {
        var fresh = step.Action is "case-role" or "case-appeal";
        var version = 0;
        if (!step.Confirm || step.View.Instance is not { } instance || string.IsNullOrEmpty(step.View.ActorKey) ||
            !fresh && (!int.TryParse(step.Version, out version) || version <= 0 || step.View.Selected?.Id != step.NoteId))
            throw new NexusNotice("Открой актуальную карточку и проверь действие.", step.View);

        return ("cases/action", new
        {
            Instance = instance, ExpectedActor = step.View.ActorKey, OperationId = Guid.NewGuid(),
            step.Action, step.Text, Confirmed = true, Id = fresh ? 0 : step.NoteId, Version = version,
            Role = step.Action == "case-role" ? step.Role : null,
            Ban = step.Action == "case-appeal" ? step.NoteId : 0,
        }, fresh ? "Заявка отправлена." : "Заявка обновлена.");
    }

    internal static NexusView After(NexusStep step, string response)
    {
        using var document = JsonDocument.Parse(response);
        var id = Int(document.RootElement, "id");
        if (id <= 0 || step.View.Route is "cases/self" or "staff/cases" && id != step.NoteId)
            throw new NexusNotice("Обнови список заявок.");
        return step.View.Route is "cases/self" or "staff/cases"
            ? step.View with { Slice = 0 }
            : Open(List(step.View, false), id);
    }

    internal static string Error(HttpStatusCode status, string body)
    {
        string? code = null;
        try
        {
            using var document = JsonDocument.Parse(body);
            code = Text(document.RootElement, "code");
        }
        catch (JsonException) { }

        return code switch
        {
            "duplicate" => "Такая заявка уже есть. Открой «Мои заявки» и дополни её.",
            "allowed" => "У тебя уже есть допуск к этой роли.",
            "role" => "На эту роль сейчас нельзя подать заявку.",
            "inactive" => "Ограничение уже не действует.",
            "manual" => "Исполнение не подтверждено. Проверь актуальную запись через игровые инструменты.",
            "verify" => "Ограничение уже не действует. Обнови заявку и нажми «Проверить исполнение».",
            "unchanged" => "Игра пока не подтверждает изменение. Проверь допуск или наказание.",
            "limit" => "За час можно подать до восьми заявок. Повтори попытку позже.",
            "stale" => "Заявка изменилась. Обнови её перед следующим действием.",
            "identity" => "Привязка или игровой сервер изменились. Открой /nexus panel заново.",
            _ when status == HttpStatusCode.Forbidden => "Недостаточно прав для этого действия.",
            _ when status == HttpStatusCode.NotFound => "Заявка или выбранное наказание недоступны.",
            _ => "Не удалось подтвердить действие. Проверь список заявок.",
        };
    }
}

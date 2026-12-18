using Discord;

namespace Content.DiscordBot.Modules;

internal static class NexusAlerts
{
    internal static NexusView Settings(NexusView parent) =>
        new("alerts", "Уведомления", Back: parent, Instance: parent.Instance, ActorKey: parent.ActorKey);

    internal static string Summary(NexusPreferences prefs)
    {
        var active = new List<string>();
        if (prefs.Enabled)
            active.Add("Обращения и наказания");
        if (prefs.Role is { } role)
            active.Add($"Допуск · **{NexusLabels.SafeText(NexusLabels.Tracker(role), 70)}**");
        if (prefs.Watch is { Any: true } watch)
            active.Add(NexusLive.Summary(watch));
        return active.Count == 0
            ? "Пока выключены. Выбери события в разделе «Уведомления»."
            : string.Join("\n", active);
    }

    internal static NexusPanel Render(NexusView view, NexusAccess access, NexusPreferences preferences)
    {
        var card = new EmbedBuilder().WithAuthor("RuCM Nexus · Уведомления")
            .WithTitle("Личные сообщения")
            .WithDescription("Сообщения приходят в Discord. Текст обращений и причины наказаний в них не попадают.")
            .WithColor(new Color(0x28A99C));
        var active = preferences.DutyUntil != null;
        if (access.Tickets || active || preferences.DutyNotice != null)
        {
            var state = preferences.DutyUntil is { } until
                ? $"Включено до <t:{until.ToUnixTimeSeconds()}:t>. Остановить можно в любой момент."
                : "Можно дежурить 2 часа без входа в игру.";
            if (preferences.DutyNotice is { } notice)
                state = notice;
            card.AddField("На дежурстве", $"{state}\nНовые ахелпы, назначения и повторные вопросы. Смена закончится при перезапуске игры или бота.");
        }

        if (preferences.Available)
        {
            card.AddField("Раунд, карта и свободные места", NexusLive.Summary(preferences.Watch));
            card.AddField("Личные события · обращения и наказания", preferences.Enabled
                ? "Включены. Отключение сохранит напоминания о ролях и раундах."
                : "Выключены. При включении я пришлю проверочное сообщение, если это первая подписка.");
            card.AddField("Допуск по времени", preferences.Role is { } role
                ? $"Напомнить о роли **{NexusLabels.SafeText(NexusLabels.Tracker(role), 70)}**"
                : "Выбери должность в разделе «Допуск к ролям» и нажми «Напомнить».");
        }
        else
            card.AddField("Личные события", "На этом сервере подписки на игровые события пока отключены.");

        var panel = new NexusPanel(card.Build());
        if (active)
            panel.Button(0, "Закончить смену", new(view, "duty-off"));
        else if (access.Tickets)
            panel.Button(0, "Дежурить 2 часа", new(view, "duty-on"), ButtonStyle.Success);
        if (preferences.Available)
        {
            panel.Button(1, "Раунды и места", new(NexusLive.Server(view)), ButtonStyle.Primary);
            if (preferences.Watch is { Any: true })
                panel.Button(1, "Не следить за сервером", new(view, "watch-off"));
            if (!preferences.Enabled)
                panel.Button(2, "Включить личные события", new(view, "personal-on"), ButtonStyle.Primary);
            if (preferences.Role != null)
                panel.Button(2, "Убрать напоминание", new(view, "untrack"));
            if (preferences.Enabled)
                panel.Button(2, "Отключить личные события", new(view, "personal-off"));
        }
        panel.Button(3, "Вернуться", new(view.Back ?? NexusView.Home));
        panel.Button(3, "Обновить", new(view));
        return panel;
    }

    internal static Task<string> Apply(NexusSubscriptions subscriptions, ulong actor, NexusStep step,
        NexusAccess access, NexusPreferences prefs) => step.Action switch
    {
        "duty-on" when access.Tickets => subscriptions.ConfigureDutyAsync(actor, true),
        "duty-off" => subscriptions.ConfigureDutyAsync(actor, false),
        "personal-on" => subscriptions.ConfigureAsync(actor, true, prefs.Role ?? "", prefs.WatchKey),
        "personal-off" => subscriptions.ConfigureAsync(actor, false, prefs.Role ?? "", prefs.WatchKey),
        "track" when step.Role is { Length: > 0 } => subscriptions.TrackRoleAsync(actor, step.Role, prefs.WatchKey),
        "untrack" => subscriptions.TrackRoleAsync(actor, null, prefs.WatchKey),
        var action when action.StartsWith("watch-", StringComparison.Ordinal) =>
            subscriptions.WatchAsync(actor, action, step.Role, step.RoleName, prefs.WatchKey),
        _ => throw new NexusNotice("Доступ к уведомлениям изменился. Обнови настройки.", NexusView.Home),
    };
}

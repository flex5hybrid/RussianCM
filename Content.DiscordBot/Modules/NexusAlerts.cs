using Discord;

namespace Content.DiscordBot.Modules;

internal static class NexusAlerts
{
    internal static NexusView Settings(NexusView parent) =>
        new("alerts", "Уведомления", Back: parent, Instance: parent.Instance, ActorKey: parent.ActorKey);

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
            card.AddField("Мои обращения и наказания", preferences.Enabled ? "Включено" : "Выключено");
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
            if (!preferences.Enabled)
                panel.Button(1, "Следить за обращениями и наказаниями", new(view, "personal-on"), ButtonStyle.Primary);
            if (preferences.Role != null)
                panel.Button(2, "Убрать напоминание", new(view, "untrack"));
            if (preferences.Enabled)
                panel.Button(2, "Отключить все личные", new(view, "personal-off"));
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
        "personal-on" => subscriptions.ConfigureAsync(actor, true, prefs.Role ?? ""),
        "personal-off" => subscriptions.ConfigureAsync(actor, false, ""),
        "track" when step.Role is { Length: > 0 } => subscriptions.TrackRoleAsync(actor, step.Role),
        "untrack" => subscriptions.TrackRoleAsync(actor, null),
        _ => throw new NexusNotice("Доступ к уведомлениям изменился. Обнови настройки.", NexusView.Home),
    };
}

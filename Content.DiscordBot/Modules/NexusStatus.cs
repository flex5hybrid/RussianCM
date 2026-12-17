using Discord;

namespace Content.DiscordBot.Modules;

internal static class NexusStatus
{
    internal static NexusPanel Render(NexusView view, NexusAccess rights, TimeSpan elapsed)
    {
        var current = new List<string>();
        var missing = new List<string>();
        void Permission(bool enabled, string feature, string flags)
        {
            if (enabled)
                current.Add(feature);
            else
                missing.Add($"{feature} · `{flags}`");
        }

        Permission(rights.Tickets, "Очередь и ответы", "Adminhelp");
        Permission(rights.Profiles, "Поиск и профили", "ViewNotes");
        Permission(rights.NotesWrite && rights.Profiles, "Изменение заметок", "ViewNotes + EditNotes");
        Permission(rights.Penalties, "Наказания игроков", "Ban");
        Permission(rights.Logs, "Журнал событий", "Logs + Pii");
        Permission(rights.Metrics, "Статистика обращений", "Adminhelp + Admin");

        var card = new EmbedBuilder().WithAuthor("RuCM Nexus · Мой доступ")
            .WithTitle("Аккаунт привязан")
            .WithDescription($"Игровой сервер ответил за **{Math.Ceiling(elapsed.TotalMilliseconds)} мс**. Личный кабинет доступен.")
            .WithColor(new Color(0x28A99C));
        if (current.Count > 0)
            card.AddField("Доступно по игровым правам", string.Join("\n", current));
        if (missing.Count > 0)
        {
            card.AddField("Для остальных разделов нужны права", string.Join("\n", missing));
            card.AddField("Если права пропали", "Проверь свой аккаунт в профиле. После `deadmin` верни права через `readmin` в игре. Затем нажми «Проверить снова».");
        }
        card.WithFooter("Для дежурства вход в игру не требуется. Права проверяются при каждом действии.");
        var panel = new NexusPanel(card.Build());
        if (rights.Tickets)
            panel.Button(0, "К очереди", new(NexusView.Queue()), ButtonStyle.Success);
        panel.Button(0, "Мой профиль", new(NexusView.Profile));
        panel.Button(1, "Проверить снова", new(view), ButtonStyle.Primary);
        if (rights.Profiles)
            panel.Button(2, "Найти игрока", new(view, "find"));
        else if (rights.Penalties)
            panel.Button(2, "Наказания игрока", new(view, "penalty-lookup"));
        if (rights.Logs)
            panel.Button(2, "Журнал", new(new("staff/logs", "Журнал", Back: view)));
        if (rights.Penalties)
            panel.Button(3, "Заявки и апелляции", new(NexusCases.List(view, staff: true)));
        return panel;
    }
}

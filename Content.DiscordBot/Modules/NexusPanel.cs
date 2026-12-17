using System.Text.Json;
using Discord;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Nexus.Ui.Tests")]

namespace Content.DiscordBot.Modules;

// Routes and input stay on the bot. Discord only receives a random panel key and an option number.
internal sealed record NexusView(string Route, string Title, string Query = "", int Page = 0, int Slice = 0,
    NexusView? Back = null, Guid? Instance = null, int Round = 0, Guid? Player = null, int Ticket = 0,
    string? Account = null, bool Details = false, string[]? Cursors = null,
    string? Version = null, DateTimeOffset? OpenedAt = null, NexusSelection? Selected = null,
    bool? Online = null, string? ActorKey = null, bool Characters = false, bool RoundHistory = false)
{
    internal static NexusView Home => new("panel", "Мой Nexus");
    internal static NexusView Profile => new("profile/self", "Личный профиль");
    internal static NexusView Queue(string filter = "active") => new("tickets", filter switch
    {
        "open" => "Свободные обращения",
        "waiting" => "Ждут ответа",
        "mine" => "В работе у меня",
        "closed" => "Закрытые обращения",
        _ => "Активные обращения",
    }, "filter=" + filter);

    internal string Path
    {
        get
        {
            var query = Query;
            if (Page > 0)
                query += (query.Length > 0 ? "&" : "") + $"page={Page}";
            return query.Length == 0 ? Route : $"{Route}?{query}";
        }
    }
}

internal sealed record NexusSelection(int Id, string Kind);

internal sealed record NexusStep(NexusView View, string Action = "open", string Text = "",
    int NoteId = 0, DateTimeOffset? Revision = null, bool Confirm = false, string? Role = null,
    string? RoleName = null, int? Minutes = null, string? Version = null, string? ExistingPenalty = null,
    bool GovforTraining = false)
{
    internal bool UsesForm => !Confirm && (Action.StartsWith("case-", StringComparison.Ordinal) ||
        Action is "player-reply" or "project-search" or "public-search" or "find" or "log-search" or "reply" or "comment" or "close"
        or "reopen" or "assign" or "add-note" or "edit-note" or "archive-note" or "role-search"
        or "server-ban" or "role-ban" or "edit-ban" or "pardon" or "ticket-number" or "metrics-range" or "penalty-lookup");
    internal bool Writes => Confirm || Action is "claim" or "release" or "acknowledge";
    internal bool Penalty => Action is "server-ban" or "role-ban" or "edit-ban" or "pardon";
    internal bool NeedsDuration => Penalty && Action != "pardon";
    internal bool Preference => Action.StartsWith("watch-", StringComparison.Ordinal) ||
        Action is "duty-on" or "duty-off" or "personal-on" or "personal-off" or "track" or "untrack";
}

// A single-use set of transitions, independent for each ephemeral message. Never cache API responses.
internal sealed class NexusPanels(TimeProvider clock)
{
    private sealed record Entry(ulong Owner, DateTimeOffset Until, IReadOnlyDictionary<string, NexusStep> Options);
    private readonly Dictionary<string, Entry> _active = new();

    internal void Keep(ulong owner, NexusPanel panel, bool shortLived = false)
    {
        lock (_active)
        {
            var now = clock.GetUtcNow();
            foreach (var key in _active.Where(pair => pair.Value.Until <= now).Select(pair => pair.Key).ToArray())
                _active.Remove(key);

            var owned = _active.Where(pair => pair.Value.Owner == owner).ToArray();
            if (owned.Length >= 16)
                _active.Remove(owned[0].Key);
            if (_active.Count >= 1024)
                _active.Remove(_active.MinBy(pair => pair.Value.Until).Key);
            var ttl = shortLived || panel.Options.Values.Any(step => step.Confirm || step.Text.Length > 0) ? 2 : 15;
            _active.Add(panel.Key, new Entry(owner, now.AddMinutes(ttl), panel.Options));
        }
    }

    // Distinct from a modal launched inside a private card. Its original message belongs to the whole forum.
    internal Modal ForumForm(ulong owner, NexusStep step)
    {
        if (!step.UsesForm || !NexusForumActions.IsForm(step.Action) || step.View.Route != "tickets/history")
            throw new InvalidOperationException();
        var holder = new NexusPanel(new EmbedBuilder().WithTitle("Ахелп").Build());
        holder.Options.Add("forum", step);
        var modal = NexusForms.Create(step, $"nx:{holder.Key}:forum");
        Keep(owner, holder, shortLived: true);
        return modal;
    }

    // CMU14 method. Diagnose rejected confirmations without recording the panel key, actor or message.
    internal NexusStep? Take(ulong actor, string customId, string? selected, bool submitted = false)
    {
        static NexusStep? Reject(string reason)
        {
            Console.Error.WriteLine($"Nexus panel rejected ({reason}).");
            return null;
        }

        var parts = customId.Split(':');
        if (parts.Length != 3 || parts[0] != (submitted ? "nxf" : "nx"))
            return Reject("malformed-control");

        var choice = selected == null ? parts[2] : $"{parts[2]}.{selected}";
        lock (_active)
        {
            if (!_active.TryGetValue(parts[1], out var entry))
                return Reject("already-used-or-unknown");
            if (entry.Owner != actor)
                return Reject("owner");
            if (entry.Until <= clock.GetUtcNow())
            {
                _active.Remove(parts[1]);
                return Reject("expired");
            }
            if (!entry.Options.TryGetValue(choice, out var step))
                return Reject("unknown-option");
            if (submitted && !step.UsesForm)
                return Reject("form-unexpected");

            // Opening a form doesn't consume the screen. Dismissing it leaves navigation usable.
            if (submitted || !step.UsesForm && step.Action != "export")
                _active.Remove(parts[1]);
            return step;
        }
    }
}

internal sealed class NexusPanel(Embed card)
{
    internal readonly string Key = Guid.NewGuid().ToString("N");
    internal readonly Dictionary<string, NexusStep> Options = new();
    internal Embed Card { get; } = card;
    internal byte[]? Portrait { get; init; }
    private readonly ComponentBuilder _controls = new();
    private readonly Dictionary<int, int> _rows = new();
    internal MessageComponent Controls => _controls.Build();

    // Discord.Net appends a row for each out-of-range index. Collapse gaps left by hidden actions.
    private int Row(int slot)
    {
        if (!_rows.TryGetValue(slot, out var index))
            _rows.Add(slot, index = _rows.Count);
        return index;
    }

    internal void Button(int row, string label, NexusStep step, ButtonStyle style = ButtonStyle.Secondary)
    {
        var key = Options.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Options.Add(key, step);
        _controls.WithButton(label, $"nx:{Key}:{key}", style, row: Row(row));
    }

    internal void Link(int row, string label, Uri link) =>
        _controls.WithButton(label, style: ButtonStyle.Link, url: link.AbsoluteUri, row: Row(row));

    internal void Menu(int row, string prompt, IEnumerable<(string Label, NexusStep Step)> entries)
    {
        var key = $"m{row}";
        var menu = new SelectMenuBuilder($"nx:{Key}:{key}", placeholder: prompt);
        var index = 0;
        foreach (var (label, step) in entries.Take(25))
        {
            var value = (++index).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Options.Add($"{key}.{value}", step);
            menu.AddOption(Limit(label, 48), value);
        }

        if (index > 0)
            _controls.WithSelectMenu(menu, Row(row));
    }

    internal static string Limit(string? value, int runes)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "—";

        var text = string.Concat(value.EnumerateRunes().Take(runes)
            .Where(r => System.Text.Rune.GetUnicodeCategory(r) != System.Globalization.UnicodeCategory.Format)
            .Select(r => System.Text.Rune.IsControl(r) ? " " : r.ToString())).Trim();
        return text.Length == 0 ? "—" : text;
    }
}

internal sealed record NexusAccess(bool Tickets, bool Profiles, bool NotesWrite, bool Penalties, bool Logs, bool Metrics)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static NexusAccess Read(JsonElement session)
    {
        var rights = NexusCards.Property(session, "access");
        return rights.ValueKind == JsonValueKind.Object
            ? rights.Deserialize<NexusAccess>(Json) ?? throw new JsonException()
            : new NexusAccess(false, false, false, false, false, false);
    }
}

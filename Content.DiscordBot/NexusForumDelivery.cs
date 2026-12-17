using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Content.DiscordBot.Modules;

namespace Content.DiscordBot;

// The transport may signal this only after checking the parent forum and confirming a missing thread/root.
internal sealed class NexusForumThreadGoneException : Exception { }

internal sealed class NexusForumDelivery
{
    private enum Step { Ready, Creating, Sending, Updating }

    // Only opaque identifiers and delivery state live on disk. Message bodies are always re-read from the game.
    private sealed record Work(string Ticket, string Event, int Sent, Step Step, bool Created,
        NexusForumBinding? FromLobby = null);
    private sealed record Progress(ulong Guild, ulong Forum, string? Cursor, Work? Pending);
    private sealed record Entry(ulong Guild, ulong Forum, NexusForumBinding Binding, DateTimeOffset Updated);
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8,
    };

    private readonly string _directory;
    private readonly ulong _guild;
    private readonly ulong _forum;
    private readonly INexusForumTransport _transport;
    private readonly TimeSpan _retention;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _writer = new(1, 1);
    private DateTimeOffset _nextCleanup;
    private string Checkpoint => Path.Combine(_directory, "progress.json");

    internal NexusForumDelivery(string directory, ulong guild, ulong forum, INexusForumTransport transport,
        int retentionDays = 30, TimeProvider? clock = null)
    {
        if (!Path.IsPathFullyQualified(directory) || guild == 0 || forum == 0)
            throw new ArgumentException("Invalid Nexus forum destination.");
        if (retentionDays is < 1 or > 365)
            throw new ArgumentOutOfRangeException(nameof(retentionDays));
        _guild = guild;
        _forum = forum;
        _transport = transport;
        _directory = Path.Combine(directory, Number(guild), Number(forum));
        _retention = TimeSpan.FromDays(retentionDays);
        _clock = clock ?? TimeProvider.System;
    }

    private static string Number(ulong id) => id.ToString(CultureInfo.InvariantCulture);
    private string TicketPath(string marker) => Path.Combine(_directory, "ticket-" + marker + ".json");
    private string ThreadPath(ulong thread) => Path.Combine(_directory, "thread-" + Number(thread) + ".json");
    private static string Marker(string identity) =>
        "NX-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 8));

    private string Ticket(Guid instance, int round, int ticket, Guid player) =>
        Marker(FormattableString.Invariant($"{_guild}/{_forum}/{instance:N}/{round}/{ticket}/{player:N}"));

    private string Ticket(NexusForumBinding binding) =>
        Ticket(binding.Instance, binding.Round, binding.Ticket, binding.Player);

    private static bool ValidId(string? value) =>
        value?.Length == 32 && Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty;

    private static bool ValidMarker(string? value) =>
        value is { Length: 19 } && value.StartsWith("NX-", StringComparison.Ordinal) && value.Skip(3).All(char.IsAsciiHexDigit);

    internal async Task<string?> CursorAsync(CancellationToken cancel)
    {
        // Polls also expire old links on a quiet server. Button lookups never wait for the sender.
        if (await _writer.WaitAsync(0, cancel))
        {
            try
            {
                if (_clock.GetUtcNow() >= _nextCleanup)
                {
                    using var lease = Lease();
                    var state = await ResumeAsync(cancel);
                    await CleanupAsync(state.Pending, cancel);
                    return state.Cursor;
                }
            }
            finally
            {
                _writer.Release();
            }
        }
        return (await LoadAsync(cancel)).Cursor;
    }

    internal async Task<NexusForumBinding?> FindAsync(ulong thread, CancellationToken cancel)
    {
        if (thread == 0)
            return null;
        var index = await ReadEntryAsync(ThreadPath(thread), cancel);
        if (index == null || index.Binding.Thread != thread)
            return null;
        var marker = Ticket(index.Binding);
        var entry = await ReadEntryAsync(TicketPath(marker), cancel);
        if (entry == null || entry.Binding != index.Binding)
            return null;
        if (Expired(entry) && (await LoadAsync(cancel)).Pending?.Ticket != marker)
            return null;
        return entry.Binding;
    }

    internal async Task DeliverAsync(NexusForumEvent line, CancellationToken cancel, bool gap = false)
    {
        if (!ValidId(line.Cursor) || line.Instance == Guid.Empty || line.Round < 0 ||
            line.Ticket <= 0 || line.Player == Guid.Empty)
            throw new JsonException("Invalid Nexus forum event.");

        await _writer.WaitAsync(cancel);
        try
        {
            using var lease = Lease();
            var state = await ResumeAsync(cancel);
            if (string.Equals(state.Cursor, line.Cursor, StringComparison.OrdinalIgnoreCase))
                return;
            var ticket = Ticket(line.Instance, line.Round, line.Ticket, line.Player);
            var marker = Marker(ticket + "/" + line.Cursor.ToLowerInvariant());
            if (state.Pending is { } pending && (pending.Event != marker || pending.Ticket != ticket))
            {
                if (!gap)
                    throw new InvalidOperationException("A previous Nexus forum operation is still pending.");
                // Only an explicit outbox gap permits moving past an event which is no longer available.
                state = state with { Pending = null };
            }

            await CleanupAsync(state.Pending, cancel);
            await DeliverLockedAsync(line, state, ticket, marker, cancel);
        }
        finally
        {
            _writer.Release();
        }
    }

    // CMU14 method. Only a new thread needs a title, including after a confirmed deletion.
    private async Task DeliverLockedAsync(NexusForumEvent line, Progress state, string ticket, string marker,
        CancellationToken cancel)
    {
        var entry = await ReadEntryAsync(TicketPath(ticket), cancel);
        if (entry == null && state.Pending == null && line.Kind == "status" && line.PreviousRound == 0 && line.Round > 0)
        {
            var key = Ticket(line.Instance, 0, line.Ticket, line.Player);
            if ((await ReadEntryAsync(TicketPath(key), cancel))?.Binding is { } lobby)
            {
                if (lobby.Round != 0 || lobby.Instance != line.Instance || lobby.Ticket != line.Ticket ||
                    lobby.Player != line.Player || (await ReadEntryAsync(ThreadPath(lobby.Thread), cancel))?.Binding != lobby)
                    throw new JsonException("Invalid Nexus lobby thread.");

                // Persist the destination before rewriting either index. The ticket itself survives the first round start.
                var move = lobby with { Round = line.Round };
                state = state with { Pending = new Work(ticket, marker, 0, Step.Ready, false, move) };
                await WriteAsync(Checkpoint, state);
                state = await ResumeAsync(cancel);
                entry = await ReadEntryAsync(TicketPath(ticket), cancel) ?? throw new JsonException();
            }
        }
        var binding = entry?.Binding;
        if (binding != null)
        {
            // A damaged link must never route private text to another bot-owned thread in this forum.
            if (binding.Instance != line.Instance || binding.Round != line.Round ||
                binding.Ticket != line.Ticket || binding.Player != line.Player ||
                (await ReadEntryAsync(ThreadPath(binding.Thread), cancel))?.Binding != binding)
                throw new JsonException("Nexus forum ticket does not match the stored binding.");
        }

        var header = NexusForumCards.Header(line, ticket);
        var work = state.Pending ?? new Work(ticket, marker, 0, Step.Ready, binding == null);
        // The game emits an opening status immediately before the first player message.
        // The starter itself presents that status, so do not insert an empty echo into the dialog.
        IReadOnlyList<NexusForumPost> messages = work.Created && NexusForumCards.Opening(line)
            ? [] : NexusForumCards.Messages(line, marker);
        if (work.Sent > messages.Count || work.Step == Step.Sending && work.Sent == messages.Count)
            throw new JsonException("Nexus forum event changed during delivery.");

        // Before POST, persist intent. Only ambiguous operations require a read-back from Discord.
        // Confirmations must reach disk even if shutdown was requested while a REST call was in flight.
        Task Save(Work next) => WriteAsync(Checkpoint, state with { Pending = next });
        if (binding == null)
        {
            cancel.ThrowIfCancellationRequested();
            var recover = work.Step == Step.Creating;
            work = new Work(ticket, marker, 0, Step.Creating, true);
            await Save(work);
            var created = await _transport.CreateAsync(NexusForumCards.Title(line), header, ticket, recover, cancel);
            if (created.Thread == 0 || created.Header == 0)
                throw new InvalidOperationException("Discord did not confirm the forum thread.");

            binding = new NexusForumBinding(created.Thread, created.Header, line.Instance, line.Round, line.Ticket, line.Player);
            var existing = await ReadEntryAsync(ThreadPath(binding.Thread), CancellationToken.None);
            if (existing != null && existing.Binding != binding)
                throw new InvalidOperationException("Discord thread is already bound to another ticket.");
            await BindAsync(binding, ticket);
            work = work with { Step = Step.Ready };
            await Save(work);
        }

        try
        {
            while (work.Sent < messages.Count)
            {
                cancel.ThrowIfCancellationRequested();
                var recover = work.Step == Step.Sending;
                await Save(work with { Step = Step.Sending });
                var part = marker + "." + work.Sent.ToString(CultureInfo.InvariantCulture);
                await _transport.SendAsync(binding.Thread, messages[work.Sent], part, recover, cancel);
                work = work with { Sent = work.Sent + 1, Step = Step.Ready };
                await Save(work);
            }

            // The starter message was created with this event's header. Later edits are idempotent.
            if (!work.Created)
            {
                cancel.ThrowIfCancellationRequested();
                await Save(work with { Step = Step.Updating });
                await _transport.UpdateHeaderAsync(binding, header, cancel);
            }
            if (entry != null)
                await BindAsync(binding, ticket);

            await WriteAsync(Checkpoint, state with { Cursor = line.Cursor, Pending = null });
        }
        catch (NexusForumThreadGoneException)
        {
            // Invalidate the authoritative forward link first. Old buttons cannot resolve into a replacement.
            File.Delete(TicketPath(ticket));
            File.Delete(ThreadPath(binding.Thread));
            await Save(new Work(ticket, marker, 0, Step.Ready, true));
            throw;
        }
    }

    private async Task BindAsync(NexusForumBinding binding, string ticket)
    {
        var entry = new Entry(_guild, _forum, binding, _clock.GetUtcNow());
        // A crash between writes leaves only an inert reverse index. The creation intent survives.
        await WriteAsync(ThreadPath(binding.Thread), entry);
        await WriteAsync(TicketPath(ticket), entry);
    }

    // Called with the writer lease held, before expiry or gap handling. Finish a partial two-index move even
    // when the original event has since expired from the outbox. Both the old and new identity must match.
    private async Task<Progress> ResumeAsync(CancellationToken cancel)
    {
        var state = await LoadAsync(cancel);
        if (state.Pending is not { FromLobby: { } target } pending)
            return state;
        if (target.Round <= 0 || pending.Ticket != Ticket(target) || pending.Step != Step.Ready ||
            pending.Sent != 0 || pending.Created)
            throw new JsonException("Invalid Nexus lobby move.");

        var source = target with { Round = 0 };
        var oldPath = TicketPath(Ticket(source));
        var old = (await ReadEntryAsync(oldPath, cancel))?.Binding;
        var moved = (await ReadEntryAsync(TicketPath(pending.Ticket), cancel))?.Binding;
        var reverse = (await ReadEntryAsync(ThreadPath(target.Thread), cancel))?.Binding;
        if (old == null && moved == null || old != null && old != source || moved != null && moved != target ||
            reverse != source && reverse != target)
            throw new JsonException("Conflicting Nexus lobby move.");

        await BindAsync(target, pending.Ticket);
        File.Delete(oldPath);
        state = state with { Pending = pending with { FromLobby = null } };
        await WriteAsync(Checkpoint, state);
        return state;
    }

    private async Task<Progress> LoadAsync(CancellationToken cancel)
    {
        var state = await ReadAsync<Progress>(Checkpoint, cancel);
        if (state == null)
        {
            if (Directory.Exists(_directory) && Directory.EnumerateFiles(_directory, "*.json").Any())
                throw new JsonException("Missing Nexus forum checkpoint for an existing destination.");
            return new Progress(_guild, _forum, null, null);
        }
        if (state.Guild != _guild || state.Forum != _forum ||
            state.Cursor != null && !ValidId(state.Cursor) ||
            state.Pending is { } work && (!ValidMarker(work.Ticket) || !ValidMarker(work.Event) ||
                work.Sent < 0 || !Enum.IsDefined(work.Step)))
            throw new JsonException("Invalid Nexus forum checkpoint.");
        return state;
    }

    private async Task<Entry?> ReadEntryAsync(string path, CancellationToken cancel)
    {
        var entry = await ReadAsync<Entry>(path, cancel);
        if (entry == null)
            return null;
        if (entry.Guild != _guild || entry.Forum != _forum || entry.Updated == default ||
            entry.Binding is not { Thread: > 0, Header: > 0, Round: >= 0, Ticket: > 0 } binding ||
            binding.Player == Guid.Empty || binding.Instance == Guid.Empty ||
            path != TicketPath(Ticket(binding)) && path != ThreadPath(binding.Thread))
            throw new JsonException("Invalid Nexus forum binding.");
        return entry;
    }

    private bool Expired(Entry entry) => _clock.GetUtcNow() - entry.Updated >= _retention;

    private async Task CleanupAsync(Work? pending, CancellationToken cancel)
    {
        var now = _clock.GetUtcNow();
        if (now < _nextCleanup)
            return;

        foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            cancel.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (!name.StartsWith("ticket-NX-", StringComparison.Ordinal) && !name.StartsWith("thread-", StringComparison.Ordinal))
                continue;
            try
            {
                var entry = await ReadEntryAsync(path, cancel);
                if (entry != null && pending?.Ticket != Ticket(entry.Binding) && Expired(entry))
                    File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Never delete a malformed binding or let an unrelated damaged index stall the feed.
            }
        }
        _nextCleanup = now.AddDays(1);
    }

    private FileStream Lease()
    {
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(_directory);
        else
            Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new FileStream(Path.Combine(_directory, "delivery.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    private static async Task<T?> ReadAsync<T>(string path, CancellationToken cancel) where T : class
    {
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            if (file.Length is 0 or > 4096)
                throw new JsonException("Invalid Nexus forum state size.");
            return await JsonSerializer.DeserializeAsync<T>(file, Json, cancel)
                ?? throw new JsonException("Empty Nexus forum state.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static async Task WriteAsync<T>(string path, T data)
    {
        var temp = path + ".tmp";
        var options = new FileStreamOptions
        {
            Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using (var file = new FileStream(temp, options))
        {
            await JsonSerializer.SerializeAsync(file, data);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}

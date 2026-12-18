using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Content.Server._RuMC14.Nexus;

internal sealed record NexusForumEvent(string Cursor, Guid Instance, int Round, int Ticket, Guid Player,
    string PlayerName, DateTimeOffset Timestamp, string Kind, string? AuthorName, string? Text, string Status,
    string? ClaimedBy, bool Waiting, bool Acknowledged, string Version, int? PreviousRound = null, bool Answered = false);

internal sealed record NexusForumPage(List<NexusForumEvent> Events, bool More, bool Gap);

// Only events captured during opt-in enter this outbox. Never backfill from the game archive.
// One writer preserves gameplay order across concurrent reads, process restarts and lobby round zero.
internal sealed class NexusForumFeed : IDisposable
{
    private const int PageSize = 25;
    private readonly record struct Pending(NexusForumEvent Event, long Created, bool Gap);
    private readonly Channel<Pending> _queue;
    private readonly object _disk = new();
    private readonly string _directory;
    private readonly string _path;
    private readonly TimeSpan _retention;
    private readonly Action<string> _warning;
    private readonly TimeProvider _clock;
    private readonly Task _writer;
    private DateTimeOffset _nextPrune;
    private bool _missing;
    private volatile bool _stopping;

    internal NexusForumFeed(string directory, NexusForumAccess access, TimeSpan retention, Action<string> warning,
        TimeProvider? clock = null, int capacity = 1024)
    {
        _directory = Path.Combine(directory, "ForumFeed");
        _path = Path.Combine(_directory, access.ForumId + ".sqlite");
        _retention = retention;
        _warning = warning;
        _clock = clock ?? TimeProvider.System;
        _queue = Channel.CreateBounded<Pending>(new BoundedChannelOptions(capacity)
            { SingleReader = true, SingleWriter = true });
        _writer = Task.Run(WriteAsync);
    }

    // Called only on the game thread. Keep gameplay available if the disk is unavailable.
    internal void Queue(NexusForumEvent item)
    {
        if (_queue.Writer.TryWrite(new Pending(item, _clock.GetUtcNow().ToUnixTimeSeconds(), _missing)))
        {
            _missing = false;
            return;
        }

        if (!_missing)
            _warning("Nexus forum outbox is full. The next accepted event will report a gap.");
        _missing = true;
    }

    public void Dispose()
    {
        _stopping = true;
        _queue.Writer.TryComplete();
        if (!_writer.Wait(TimeSpan.FromSeconds(2)))
            _warning("Nexus forum outbox is still flushing.");
    }

    private async Task WriteAsync()
    {
        var batch = new List<Pending>(64);
        while (await _queue.Reader.WaitToReadAsync())
        {
            batch.Clear();
            while (batch.Count < 64 && _queue.Reader.TryRead(out var entry))
                batch.Add(entry);

            var warned = false;
            while (true)
            {
                try
                {
                    lock (_disk)
                        Append(batch);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
                {
                    if (!warned || _stopping)
                        _warning($"Nexus forum outbox write failed ({ex.GetType().Name}).");
                    if (_stopping)
                        return;
                    warned = true;
                    await Task.Delay(TimeSpan.FromSeconds(1));
                }
            }
        }
    }

    private SqliteConnection Open()
    {
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(_directory);
        else
            Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _path, Pooling = false, DefaultTimeout = 2,
        }.ConnectionString);
        try
        {
            db.Open();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            using var command = db.CreateCommand();
            command.CommandText = """
                PRAGMA secure_delete=ON;
                CREATE TABLE IF NOT EXISTS events(
                    seq INTEGER PRIMARY KEY AUTOINCREMENT, cursor TEXT NOT NULL UNIQUE,
                    created INTEGER NOT NULL, missing INTEGER NOT NULL, payload BLOB NOT NULL);
                CREATE INDEX IF NOT EXISTS expiry ON events(created);
                """;
            command.ExecuteNonQuery();
            var now = _clock.GetUtcNow();
            if (now >= _nextPrune)
            {
                command.CommandText = "DELETE FROM events WHERE created < @cutoff";
                command.Parameters.AddWithValue("@cutoff", (now - _retention).ToUnixTimeSeconds());
                command.ExecuteNonQuery();
                _nextPrune = now.AddHours(1);
            }
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private void Append(List<Pending> batch)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var insert = db.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO events(cursor,created,missing,payload) VALUES(@cursor,@created,@missing,@payload)
            ON CONFLICT(cursor) DO NOTHING
            """;
        var cursor = insert.Parameters.Add("@cursor", SqliteType.Text);
        var created = insert.Parameters.Add("@created", SqliteType.Integer);
        var missing = insert.Parameters.Add("@missing", SqliteType.Integer);
        var payload = insert.Parameters.Add("@payload", SqliteType.Blob);
        foreach (var item in batch)
        {
            cursor.Value = item.Event.Cursor;
            created.Value = item.Created;
            missing.Value = item.Gap;
            payload.Value = JsonSerializer.SerializeToUtf8Bytes(item.Event, JsonSerializerOptions.Web);
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // Microsoft.Data.Sqlite is synchronous. Do not run any disk work on the gameplay thread.
    internal Task<NexusForumPage> ReadAsync(string? cursor, CancellationToken cancel)
        => Task.Run(() =>
        {
            lock (_disk)
            {
                cancel.ThrowIfCancellationRequested();
                using var db = Open();
                using var command = db.CreateCommand();
                command.Parameters.AddWithValue("@cutoff", (_clock.GetUtcNow() - _retention).ToUnixTimeSeconds());
                long after = 0;
                var gap = false;
                if (!string.IsNullOrEmpty(cursor))
                {
                    command.CommandText = "SELECT seq FROM events WHERE cursor=@cursor AND created>=@cutoff";
                    command.Parameters.AddWithValue("@cursor", cursor);
                    if (command.ExecuteScalar() is long found)
                        after = found;
                    else
                        gap = true;
                }

                command.CommandText = """
                    SELECT missing,payload FROM events WHERE seq>@after AND created>=@cutoff ORDER BY seq LIMIT @limit
                    """;
                command.Parameters.AddWithValue("@after", after);
                command.Parameters.AddWithValue("@limit", PageSize + 1);
                using var rows = command.ExecuteReader();
                var events = new List<NexusForumEvent>(PageSize);
                while (rows.Read())
                {
                    cancel.ThrowIfCancellationRequested();
                    if (events.Count == PageSize)
                        return new NexusForumPage(events, true, gap);
                    gap |= rows.GetBoolean(0);
                    events.Add(JsonSerializer.Deserialize<NexusForumEvent>((byte[]) rows[1], JsonSerializerOptions.Web)
                        ?? throw new JsonException());
                }
                return new NexusForumPage(events, false, gap);
            }
        }, cancel);
}

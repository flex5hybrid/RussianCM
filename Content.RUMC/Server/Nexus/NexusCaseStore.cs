using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Content.Server._RuMC14.Nexus;

internal sealed record NexusCaseRequest(Guid Instance, Guid OperationId, string Action, string Text, bool Confirmed,
    string? ExpectedActor, int Id = 0, int Version = 0, string? Role = null, int Ban = 0)
{
    internal bool Create => Action is "case-role" or "case-appeal";
    internal bool Staff => Action is "case-answer" or "case-approve" or "case-reject" or "case-apply" or "case-check";
    internal bool Valid => Confirmed && OperationId != Guid.Empty && Text is { Length: > 0 and <= 1000 } &&
        !string.IsNullOrWhiteSpace(Text) && !Text.Any(char.IsControl) && (Action switch
        {
            "case-role" => Id == 0 && Version == 0 && Ban == 0 && Role is { Length: > 0 and <= 120 } && !Role.Any(char.IsControl),
            "case-appeal" => Id == 0 && Version == 0 && Ban > 0 && Role == null,
            _ => (Staff || Action is "case-comment" or "case-withdraw") && Id > 0 && Version > 0 && Ban == 0 && Role == null,
        });
}

internal sealed record NexusCaseTarget(Guid Player, string Account, string Subject, string? Role = null,
    int Ban = 0, string? BanVersion = null, bool CanApply = true, bool GovforTraining = false);
internal sealed record NexusCaseLine(string Action, string Text, DateTimeOffset Time);
internal sealed record NexusCase(int Id, int Version, string Status, DateTimeOffset Updated, NexusCaseTarget Target,
    List<NexusCaseLine> History);
internal sealed record NexusCaseResult(HttpStatusCode Status, string Code, int Id = 0, bool Replay = false);
internal enum NexusCaseResolution { Applied, Expired, Available }

// Private per-instance file. The application and its append-only audit commit together.
// No record is automatically purged. Operators can back up the closed database with UserData.
internal sealed class NexusCaseStore(string userDataRoot)
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS cases(
            id INTEGER PRIMARY KEY, owner TEXT NOT NULL, target TEXT NOT NULL, metadata TEXT NOT NULL,
            status TEXT NOT NULL, version INTEGER NOT NULL, created INTEGER NOT NULL, updated INTEGER NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS one_active ON cases(owner,target)
            WHERE status IN ('open','approved','applying');
        CREATE INDEX IF NOT EXISTS personal ON cases(owner,updated DESC,id DESC);
        CREATE INDEX IF NOT EXISTS recent ON cases(owner,created);
        CREATE INDEX IF NOT EXISTS review ON cases(status,updated DESC,id DESC);
        CREATE INDEX IF NOT EXISTS latest ON cases(updated DESC,id DESC);
        CREATE TABLE IF NOT EXISTS history(
            id INTEGER NOT NULL REFERENCES cases(id), version INTEGER NOT NULL, operation TEXT NOT NULL UNIQUE,
            actor TEXT NOT NULL, fingerprint TEXT NOT NULL, action TEXT NOT NULL, message TEXT NOT NULL,
            at INTEGER NOT NULL, PRIMARY KEY(id,version));
        CREATE TRIGGER IF NOT EXISTS preserve_history BEFORE UPDATE ON history
            BEGIN SELECT RAISE(ABORT,'Case history is append-only'); END;
        CREATE TRIGGER IF NOT EXISTS no_delete BEFORE DELETE ON history
            BEGIN SELECT RAISE(ABORT,'Case history is append-only'); END;
        """;

    private SqliteConnection Open()
    {
        var directory = Path.Combine(userDataRoot, "Nexus", "Cases");
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(directory);
        else
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var path = Path.Combine(directory, "cases.sqlite");
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false, ForeignKeys = true, DefaultTimeout = 2,
        }.ConnectionString);
        try
        {
            connection.Open();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            using var schema = connection.CreateCommand();
            schema.CommandText = Schema;
            schema.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static SqliteCommand Command(SqliteTransaction tx, string sql, params (string Name, object Value)[] args)
    {
        var command = tx.Connection!.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in args)
            command.Parameters.AddWithValue("@" + name, value);
        return command;
    }

    // Microsoft.Data.Sqlite is synchronous even behind its async facade.
    internal Task<List<NexusCase>> Read(Guid? owner, int id, int page, string filter, CancellationToken cancel = default)
        => Task.Run(() =>
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction(deferred: true);
            var scope = owner == null ? "" : " AND owner=@owner";
            var query = id > 0 ? "id=@id" : filter switch
            {
                "open" => "status='open'",
                "approved" => "status IN ('approved','applying')",
                "closed" => "status IN ('rejected','withdrawn','applied','available','expired')",
                "all" => "1=1",
                _ => throw new ArgumentException(nameof(filter)),
            };
            using var rows = Command(tx, $"""
                SELECT id,version,status,updated,metadata FROM cases WHERE {query}{scope}
                ORDER BY updated DESC,id DESC LIMIT 6 OFFSET @offset
                """, ("offset", id > 0 ? 0 : page * 5));
            if (owner != null)
                rows.Parameters.AddWithValue("@owner", owner.Value.ToString("N"));
            if (id > 0)
                rows.Parameters.AddWithValue("@id", id);
            var cases = new List<NexusCase>();
            using (var reader = rows.ExecuteReader())
            {
                while (reader.Read())
                    cases.Add(new NexusCase(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2),
                        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)),
                        JsonSerializer.Deserialize<NexusCaseTarget>(reader.GetString(4)) ?? throw new JsonException(), []));
            }
            if (id > 0 && cases.Count == 1)
            {
                using var lines = Command(tx, "SELECT action,message,at FROM history WHERE id=@id ORDER BY version DESC", ("id", id));
                using var messages = lines.ExecuteReader();
                while (messages.Read())
                    cases[0].History.Add(new NexusCaseLine(messages.GetString(0), messages.GetString(1),
                        DateTimeOffset.FromUnixTimeMilliseconds(messages.GetInt64(2))));
            }
            tx.Commit();
            return cases;
        }, cancel);

    internal Task<NexusCaseResult> Change(Guid actor, NexusCaseRequest request, NexusCaseTarget? target,
        CancellationToken cancel = default, NexusCaseResolution? verified = null) => Task.Run(() =>
    {
        if (!request.Valid || (request.Create && target?.Player != actor))
            return new NexusCaseResult(HttpStatusCode.BadRequest, "input");

        using var connection = Open();
        using var tx = connection.BeginTransaction(deferred: false);
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        using (var check = Command(tx, "SELECT id,actor,fingerprint FROM history WHERE operation=@op",
                   ("op", request.OperationId.ToString("N"))))
        using (var replay = check.ExecuteReader())
        {
            if (replay.Read())
                return replay.GetString(1) == actor.ToString("N") && replay.GetString(2) == fingerprint
                    ? new NexusCaseResult(HttpStatusCode.OK, "recorded", replay.GetInt32(0), true)
                    : new NexusCaseResult(HttpStatusCode.Conflict, "operation");
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var id = request.Id;
        if (request.Create)
        {
            var owner = actor.ToString("N");
            var key = target!.Role == null ? $"ban:{target.Ban}" : $"role:{target.Role}";
            using var duplicate = Command(tx, """
                SELECT id FROM cases WHERE owner=@owner AND target=@key AND status IN ('open','approved','applying')
                """, ("owner", owner), ("key", key));
            if (duplicate.ExecuteScalar() is long existing)
                return new NexusCaseResult(HttpStatusCode.Conflict, "duplicate", (int) existing);
            using var rate = Command(tx, "SELECT COUNT(*) FROM cases WHERE owner=@owner AND created>=@since",
                ("owner", owner), ("since", now - 3600000));
            if (Convert.ToInt64(rate.ExecuteScalar()) >= 8)
                return new NexusCaseResult(HttpStatusCode.TooManyRequests, "limit");

            using var insert = Command(tx, """
                INSERT INTO cases(owner,target,metadata,status,version,created,updated)
                VALUES(@owner,@key,@data,'open',1,@now,@now) RETURNING id
                """, ("owner", owner), ("key", key), ("data", JsonSerializer.Serialize(target)), ("now", now));
            id = Convert.ToInt32(insert.ExecuteScalar());
        }
        else
        {
            using var find = Command(tx, "SELECT owner,status,version FROM cases WHERE id=@id", ("id", id));
            string status;
            using (var row = find.ExecuteReader())
            {
                if (!row.Read() || (row.GetString(0) == actor.ToString("N")) == request.Staff)
                    return new NexusCaseResult(HttpStatusCode.NotFound, "missing");
                if (row.GetInt32(2) != request.Version)
                    return new NexusCaseResult(HttpStatusCode.Conflict, "stale");
                status = row.GetString(1);
            }

            var next = (status, request.Action) switch
            {
                ("open", "case-comment" or "case-answer") when request.Version < 60 => "open",
                ("open", "case-approve") => "approved",
                ("open", "case-reject") => "rejected",
                ("open", "case-withdraw") => "withdrawn",
                ("approved", "case-apply") when request.Version < 90 => "applying",
                ("approved" or "applying", "case-check") => verified switch
                {
                    NexusCaseResolution.Applied => "applied",
                    NexusCaseResolution.Expired => "expired",
                    NexusCaseResolution.Available => "available",
                    _ => null,
                },
                _ => null,
            };
            if (next == null)
                return new NexusCaseResult(HttpStatusCode.Conflict, "stale");
            Update(tx, id, next, now);
        }

        Append(tx, id, actor, request.OperationId, fingerprint, request.Action, request.Text.Trim(), now);
        cancel.ThrowIfCancellationRequested();
        tx.Commit();
        return new NexusCaseResult(HttpStatusCode.OK, "recorded", id);
    }, cancel);

    // A committed intent always precedes the external game mutation. A crash cannot silently repeat that mutation.
    internal Task Complete(Guid actor, int id, int applyingVersion, bool success) => Task.Run(() =>
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction(deferred: false);
        using var current = Command(tx, "SELECT version FROM cases WHERE id=@id AND status='applying'", ("id", id));
        if (Convert.ToInt32(current.ExecuteScalar()) != applyingVersion)
            return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Update(tx, id, success ? "applied" : "approved", now);
        Append(tx, id, actor, Guid.NewGuid(), "", success ? "applied" : "failed", "", now);
        tx.Commit();
    });

    private static void Update(SqliteTransaction tx, int id, string next, long at)
    {
        using var update = Command(tx, "UPDATE cases SET status=@status,version=version+1,updated=@now WHERE id=@id",
            ("status", next), ("now", at), ("id", id));
        update.ExecuteNonQuery();
    }

    private static void Append(SqliteTransaction tx, int id, Guid actor, Guid op, string fingerprint, string action,
        string text, long at)
    {
        using var record = Command(tx, """
            INSERT INTO history(id,version,operation,actor,fingerprint,action,message,at)
            SELECT id,version,@op,@actor,@hash,@action,@text,@at FROM cases WHERE id=@id
            """, ("op", op.ToString("N")), ("actor", actor.ToString("N")), ("hash", fingerprint),
            ("action", action), ("text", text), ("at", at), ("id", id));
        record.ExecuteNonQuery();
    }
}

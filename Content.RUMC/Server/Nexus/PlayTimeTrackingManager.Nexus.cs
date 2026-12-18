using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Players.PlayTimeTracking;
using Robust.Shared.ContentPack;
using Robust.Shared.Player;

namespace Content.Server.Players.PlayTimeTracking;

public sealed partial class PlayTimeTrackingManager
{
    [Dependency] private IResourceManager _nexusTimeResources = default!;
    private static readonly bool NexusTimeEnabled = Environment.GetEnvironmentVariable("RUCM_NEXUS_API_TOKEN")
        is { Length: >= 32 and <= 200 };
    private readonly SemaphoreSlim _nexusWriter = new(1);
    private int _nexusLastCleanup;
    private int _nexusPending;

    private sealed partial class PlayTimeData
    {
        internal Dictionary<int, long>? NexusDays;
    }

    private string? NexusTimeDirectory => NexusTimeEnabled && _nexusTimeResources.UserData.RootDir is { } root
        ? Path.Combine(root, "Nexus", "Activity") : null;

    // Same time source as SS14. Staff grants, tracker migrations and database corrections are never sessions.
    private static void AccumulateNexusTime(PlayTimeData data, TimeSpan delta)
    {
        if (NexusTimeEnabled && delta > TimeSpan.Zero && data.ActiveTrackers.Contains(PlayTimeTrackingShared.TrackerOverall))
            SplitNexusTime(data.NexusDays ??= new(), DateTime.UtcNow, delta);
    }

    internal static void SplitNexusTime(Dictionary<int, long> days, DateTime utc, TimeSpan elapsed)
    {
        var end = utc.AddHours(3);
        var day = DateOnly.FromDateTime(end).DayNumber;
        var available = end.TimeOfDay.Ticks;
        for (var left = elapsed.Ticks; left > 0 && day > 0; day--, available = TimeSpan.TicksPerDay)
        {
            var part = Math.Min(left, available);
            if (part > 0)
                days[day] = days.GetValueOrDefault(day) + part;
            left -= part;
        }
    }

    private void SaveNexusTime(ICommonSession? only = null)
    {
        if (!NexusTimeEnabled || NexusTimeDirectory is not { } path)
            return;
        var batch = new List<(Guid Player, Dictionary<int, long> Days)>();
        foreach (var (session, data) in _playTimeData)
        {
            if (only != null && only != session || data.NexusDays is not { Count: > 0 } days)
                continue;
            batch.Add((session.UserId.UserId, days));
            data.NexusDays = null;
        }
        if (batch.Count == 0)
            return;
        if (Interlocked.Increment(ref _nexusPending) > 128)
        {
            Interlocked.Decrement(ref _nexusPending);
            _sawmill.Warning("Nexus activity storage overloaded. An interval was skipped.");
            return;
        }
        TrackPending(Task.Run(async () =>
        {
            await _nexusWriter.WaitAsync();
            try
            {
                Directory.CreateDirectory(path);
                var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3)).DayNumber;
                if (_nexusLastCleanup != today)
                {
                    foreach (var file in Directory.EnumerateFiles(path, "*.json"))
                        if (int.TryParse(Path.GetFileNameWithoutExtension(file), out var day) && day <= today - 60)
                            File.Delete(file);
                    _nexusLastCleanup = today;
                }
                await AppendNexusTime(path, batch);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _sawmill.Warning($"Nexus activity write failed ({ex.GetType().Name})");
            }
            finally
            {
                _nexusWriter.Release();
                Interlocked.Decrement(ref _nexusPending);
            }
        }));
    }

    // One private, atomically replaced file per Moscow calendar day, no profile text or Discord identifiers.
    internal static async Task AppendNexusTime(string path, List<(Guid Player, Dictionary<int, long> Days)> batch)
    {
        foreach (var day in batch.SelectMany(b => b.Days.Keys).Distinct())
        {
            var file = Path.Combine(path, $"{day}.json");
            var totals = await ReadNexusDay(file, CancellationToken.None);
            foreach (var (user, days) in batch)
                if (days.TryGetValue(day, out var ticks))
                    totals[user] = totals.GetValueOrDefault(user) + ticks;
            var temporary = file + ".tmp";
            await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(totals));
            File.Move(temporary, file, overwrite: true);
        }
    }

    private static async Task<Dictionary<Guid, long>> ReadNexusDay(string file, CancellationToken cancel)
    {
        if (!File.Exists(file))
            return new();
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, true);
        return await JsonSerializer.DeserializeAsync<Dictionary<Guid, long>>(stream, cancellationToken: cancel)
               ?? throw new JsonException();
    }

    internal static async Task<Dictionary<int, long>> ReadNexusTime(string path, Guid user, int first, int last, CancellationToken cancel)
    {
        var result = new Dictionary<int, long>();
        for (var day = first; day <= last; day++)
        {
            cancel.ThrowIfCancellationRequested();
            var file = Path.Combine(path, $"{day}.json");
            if (!File.Exists(file))
                continue;
            try
            {
                var totals = await ReadNexusDay(file, cancel);
                result[day] = totals.GetValueOrDefault(user) / TimeSpan.TicksPerSecond;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // An unknown day must not appear as a day with zero playtime.
            }
        }
        return result;
    }
}

using System.IO;
using System.Linq;
using System.Text.Json;
using Content.Server.Chat.Managers;
using Content.Server.GameTicking;
using Content.Shared._RMC14.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Server._RuMC14.Maps;

public sealed partial class RuMCMapRotationSystem : EntitySystem
{
    private const int HistoryLimit = 128;
    private static readonly ResPath HistoryPath = new("/rucm-map-rotation.ndjson");

    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private IChatManager _chat = default!;

    private readonly HashSet<string> _playedThisRound = new(StringComparer.Ordinal);
    private readonly Queue<string[]> _history = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevelChanged);
        LoadHistory();
    }

    private void OnRunLevelChanged(GameRunLevelChangedEvent args)
    {
        if (args.New == GameRunLevel.PreRoundLobby)
            _playedThisRound.Clear();
    }

    public void AddPlayedMap(string id)
    {
        _playedThisRound.Add(id);
    }

    public void CompleteRound()
    {
        var maps = _playedThisRound.Order(StringComparer.Ordinal).ToArray();
        _playedThisRound.Clear();
        Remember(maps);

        try
        {
            // A leading newline lets subsequent records survive a torn final line after a crash.
            using var stream = _resources.UserData.Open(HistoryPath, FileMode.Append, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream);
            writer.WriteLine();
            writer.WriteLine(JsonSerializer.Serialize(maps));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Unable to persist RuCM map rotation: {e.Message}");
        }
    }

    public List<T> FilterVote<T>(IReadOnlyList<T> eligible, Func<T, string> id, Func<T, string> name)
    {
        var rounds = Math.Clamp(_config.GetCVar(RMCCVars.RMCPlanetMapVoteExcludeLast), 0, HistoryLimit);
        var result = Filter(eligible, id, _history, rounds);
        if (result.Count < eligible.Count)
        {
            var available = result.Select(id).ToHashSet(StringComparer.Ordinal);
            var excluded = string.Join(", ", eligible.Where(map => !available.Contains(id(map))).Select(name).Distinct());
            _chat.DispatchServerAnnouncement(Loc.GetString("rucm-map-vote-recently-played", ("maps", excluded)));
        }

        return result;
    }

    public static List<T> Filter<T>(
        IReadOnlyList<T> eligible,
        Func<T, string> id,
        IEnumerable<string[]> history,
        int rounds)
    {
        var recent = history.TakeLast(rounds).ToArray();
        for (var first = 0; first < recent.Length; first++)
        {
            var blocked = recent.Skip(first).SelectMany(round => round).ToHashSet(StringComparer.Ordinal);
            var available = eligible.Where(map => !blocked.Contains(id(map))).ToList();
            if (available.Count > 0)
                return available;
        }

        return eligible.ToList();
    }

    private void Remember(string[] maps)
    {
        _history.Enqueue(maps);
        if (_history.Count > HistoryLimit)
            _history.Dequeue();
    }

    private void LoadHistory()
    {
        try
        {
            if (!_resources.UserData.Exists(HistoryPath))
                return;

            using var stream = _resources.UserData.Open(HistoryPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                try
                {
                    if (JsonSerializer.Deserialize<string[]>(line) is { } maps)
                        Remember(maps);
                }
                catch (JsonException)
                {
                    // An incomplete write does not invalidate earlier completed rounds.
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Unable to load RuCM map rotation: {e.Message}");
        }
    }
}

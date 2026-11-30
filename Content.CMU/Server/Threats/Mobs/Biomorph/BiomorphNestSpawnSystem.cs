using Content.Shared.CMU14.Threats.Mobs.Biomorph;
using Robust.Shared.Physics.Events;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Threats.Mobs.Biomorph;

/// <summary>
///     Global flesh-nest spawning. Every tick picks one random nest and spawns
///     one abomination at it. The base interval is 6 minutes with one nest, and
///     each additional nest reduces the interval by 4 seconds, up to 3 minutes.
///     Mimics have a 2% chance to spawn instead of a non-mimic abomination.
/// </summary>
public sealed partial class BiomorphNestSpawnSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>Base interval with one nest placed.</summary>
    public static readonly TimeSpan BaseInterval = TimeSpan.FromSeconds(360);

    /// <summary>Minimum spawn interval after the maximum 180-second reduction.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(180);

    public static readonly EntProtoId[] SpawnPool =
    {
        "AU14BiomorphSpider",
        "AU14BiomorphGrunt",
        "AU14BiomorphSkitter"
    };

    /// <summary>Seconds subtracted from the interval per extra nest beyond the first.</summary>
    public const double SecondsPerExtraNest = 4.0;

    public const float MimicSpawnChance = 0.02f;

    private TimeSpan _nextSpawnAt;

    public override void Initialize()
    {
        SubscribeLocalEvent<BiomorphFleshNestComponent, PreventCollideEvent>(OnPreventCollide);
        SubscribeLocalEvent<BiomorphFleshNestComponent, MapInitEvent>(OnNestMapInit);
    }

    private void OnNestMapInit(Entity<BiomorphFleshNestComponent> nest, ref MapInitEvent args)
    {
        if (_spawnCycleStartedAt is not { } cycleStartedAt)
            return;

        if (_scheduledNestCount == 0)
        {
            _spawnCycleStartedAt = _timing.CurTime;
            _scheduledNestCount = 1;
            _nextSpawnAt = _spawnCycleStartedAt.Value + BaseInterval;
            return;
        }

        _scheduledNestCount++;
        _nextSpawnAt = cycleStartedAt + GetSpawnInterval(_scheduledNestCount);
    }

    private void OnPreventCollide(Entity<BiomorphFleshNestComponent> nest, ref PreventCollideEvent args)
    {
        if (HasComp<BiomorphComponent>(args.OtherEntity)
            || HasComp<BiomorphMimicComponent>(args.OtherEntity)
            || HasComp<BiomorphMimicTransformedComponent>(args.OtherEntity))
        {
            args.Cancelled = true;
        }
    }

    public override void Update(float frameTime)
    {
        TimeSpan now = _timing.CurTime;

        if (_nextSpawnAt > now)
            return;

        var nests = new List<EntityUid>();
        EntityQueryEnumerator<BiomorphFleshNestComponent> query
            = EntityQueryEnumerator<BiomorphFleshNestComponent>();
        while (query.MoveNext(out EntityUid uid, out _))
        {
            nests.Add(uid);
        }

        if (nests.Count == 0)
        {
            // No nests in the world; idle out the base interval before
            // checking again. Avoids re-querying every frame.
            _spawnCycleStartedAt = now;
            _scheduledNestCount = 0;
            _nextSpawnAt = now + BaseInterval;

            return;
        }

        EntityUid chosen = _random.Pick(nests);
        EntProtoId proto = _random.Pick(SpawnPool);
        MapCoordinates coords = _transform.GetMapCoordinates(chosen);
        Spawn(proto, coords);

        _spawnCycleStartedAt = now;
        _scheduledNestCount = nests.Count;
        _nextSpawnAt = now + GetSpawnInterval(nests.Count);
    }

    private static TimeSpan GetSpawnInterval(int nestCount)
    {
        int extraNests = Math.Max(0, nestCount - 1);
        double intervalSeconds = Math.Max(MinInterval.TotalSeconds,
            BaseInterval.TotalSeconds - extraNests * SecondsPerExtraNest);
        return TimeSpan.FromSeconds(intervalSeconds);
    }

    private TimeSpan? _spawnCycleStartedAt;
    private int _scheduledNestCount;
}

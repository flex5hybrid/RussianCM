using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Map;

namespace Content.Shared.CMU14.Weapons;

public sealed class CMUFlamerZFalloffSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;

    private EntityQuery<CMUFlamerZFalloffComponent> _falloffQuery;
    private EntityQuery<CMUZLevelMapComponent> _zMapQuery;

    public override void Initialize()
    {
        base.Initialize();
        _falloffQuery = GetEntityQuery<CMUFlamerZFalloffComponent>();
        _zMapQuery = GetEntityQuery<CMUZLevelMapComponent>();
    }

    public void CopyToChain(EntityUid flamer, EntityUid chain)
    {
        if (!_falloffQuery.TryComp(flamer, out var source))
            return;

        AddComp(chain, new CMUFlamerZFalloffComponent { FalloffPerLevel = source.FalloffPerLevel });
    }

    public float GetMultiplier(EntityUid chain, EntityCoordinates aimed, EntityCoordinates landed)
    {
        if (!_falloffQuery.TryComp(chain, out var falloff) ||
            _transform.GetMap(aimed) is not { } aimedMap ||
            _transform.GetMap(landed) is not { } landedMap ||
            aimedMap == landedMap ||
            !_zMapQuery.TryComp(aimedMap, out var aimedZ) ||
            !_zMapQuery.TryComp(landedMap, out var landedZ))
        {
            return 1f;
        }

        var levels = aimedZ.Depth - landedZ.Depth;
        return levels <= 0 ? 1f : MathF.Max(0f, 1f - levels * falloff.FalloffPerLevel);
    }

    public static int Scale(int intensity, float multiplier)
    {
        return multiplier >= 1f ? intensity : Math.Max(1, (int) MathF.Round(intensity * multiplier));
    }
}

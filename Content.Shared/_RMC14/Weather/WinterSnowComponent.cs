using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Weather;

/// <summary>One precipitation clock per floor. Only cleared tiles need individual state.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true)]
public sealed partial class WinterSnowComponent : Component
{
    [AutoNetworkedField] public int Snowfall;
    [AutoNetworkedField] public Dictionary<Vector2i, int> ClearedAt = new();

    // Fractional precipitation is only needed by the server.
    public float Elapsed;

    public int Depth(Vector2i tile) =>
        SnowLayers.Depth(tile, Snowfall, ClearedAt.TryGetValue(tile, out var cleared) ? cleared : null);
}

public static class SnowLayers
{
    public const int Maximum = 8;

    public static int Depth(Vector2i tile, int snowfall, int? clearedAt)
    {
        // Adjacent tiles share a wind exposure band. Avoid randomized runtime hashes.
        var x = tile.X >> 1;
        var y = tile.Y >> 1;
        var band = unchecked((uint) (x * 73856093 ^ y * 19349663)) % 3;
        var pulses = snowfall - (clearedAt ?? 0);
        var layers = (pulses * (3 + (int) band) + 4) / 5;
        return Math.Clamp(layers + (clearedAt.HasValue ? 0 : 1), 0, Maximum);
    }
}

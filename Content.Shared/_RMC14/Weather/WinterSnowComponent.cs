using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Weather;

/// <summary>One precipitation clock per floor. Only cleared tiles need individual state.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true)]
public sealed partial class WinterSnowComponent : Component
{
    [AutoNetworkedField] public int Snowfall;
    [AutoNetworkedField] public Dictionary<Vector2i, int> ClearedAt = new();

    // Only the server counts crossings. Replicate the resulting depth change in batches.
    public readonly Dictionary<Vector2i, (int Count, int Minute)> Traffic = new();
    public bool TrailChanged;

    public void Cross(Vector2i tile)
    {
        var depth = Depth(tile);
        if (depth == 0)
            return;

        Traffic.TryGetValue(tile, out var traffic);
        var count = Snowfall - traffic.Minute >= 5 ? 1 : traffic.Count + 1;
        if (count < 4)
        {
            Traffic[tile] = (count, Snowfall);
            return;
        }

        Traffic.Remove(tile);
        // Backdate the refill clock to leave exactly one fewer layer.
        ClearedAt[tile] = Snowfall - ((depth - 1) * SnowLayers.FillMinutes + SnowLayers.Maximum - 1) / SnowLayers.Maximum;
        TrailChanged = true;
    }

    public int Depth(Vector2i tile) =>
        SnowLayers.Depth(tile, Snowfall, ClearedAt.TryGetValue(tile, out var cleared) ? cleared : null);
}

public static class SnowLayers
{
    public const int Maximum = 8;

    public static bool Cushions(int depth) => depth >= 6;

    public static float Speed(int depth) => depth switch
    {
        <= 0 => 1f,
        1 => 0.95f,
        2 => 0.90f,
        3 => 0.82f,
        4 => 0.72f,
        5 => 0.60f,
        6 => 0.45f,
        7 => 0.28f,
        _ => 0.18f, // RuCM changes — CFB-04: deep drifts remain passable.
    };

    // RuCM changes — CFB-04: interpolate between normal travel and the depth penalty.
    public static float Speed(int depth, float resistance) =>
        1f - (1f - Speed(depth)) * (1f - Math.Clamp(resistance, 0f, 1f));

    public const int FillMinutes = 30;

    public static int Depth(Vector2i tile, int snowfall, int? clearedAt)
    {
        // The clock counts complete round minutes, independent of random visual weather.
        if (clearedAt is { } start)
            return Math.Clamp((snowfall - start) * Maximum / FillMinutes, 0, Maximum);

        if (snowfall >= FillMinutes)
            return Maximum;

        // Wind bands stagger intermediate layers, but never reach eight early.
        var band = unchecked((uint) ((tile.X >> 1) * 73856093 ^ (tile.Y >> 1) * 19349663)) % 3;
        return Math.Min(Maximum - 1, 1 + (snowfall * (Maximum - 1) + (int) band * 8) / FillMinutes);
    }
}

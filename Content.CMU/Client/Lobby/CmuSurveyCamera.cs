using System.Numerics;

namespace Content.Client.CMU14.Lobby;

/// <summary>Map coordinates are fractions of the shared image bounds on every floor. View coordinates are UI units.</summary>
public sealed class CmuSurveyCamera
{
    public Vector2 Center { get; private set; } = new(0.5f);
    public float Zoom { get; private set; } = 1;
    public Vector2 Tiles { get; private set; } = Vector2.One;
    private Vector2 _view = Vector2.One;
    public Vector2 Extent { get; private set; } = Vector2.One;
    public Vector2 Project(Vector2 point) => _view / 2 + (point - Center) * Extent;
    public Vector2 Unproject(Vector2 position) => Center + (position - _view / 2) / Extent;
    public float Distance(Vector2 a, Vector2 b) => ((a - b) * Tiles).Length();

    public void Resize(Vector2 view, Vector2 tiles)
    {
        _view = Vector2.Max(view, Vector2.One);
        Tiles = Vector2.Max(tiles, Vector2.One);
        Refit();
    }

    public void Focus(Vector2 center, float zoom)
    {
        Center = center;
        Zoom = Math.Clamp(zoom, 1, 12);
        Refit();
    }

    public void Magnify(float factor, Vector2 cursor)
    {
        var anchor = Unproject(cursor);
        Focus(Center, Zoom * factor);
        Center += anchor - Unproject(cursor);
        Limit();
    }

    public void Pan(Vector2 delta)
    {
        Center -= delta / Extent;
        Limit();
    }

    private void Refit()
    {
        var fit = Vector2.Max(_view - new Vector2(50, 40), Vector2.One) / Tiles;
        Extent = Tiles * (Zoom * MathF.Min(fit.X, fit.Y));
        Limit();
    }

    private void Limit()
    {
        // At minimum magnification the whole map is centred. Leave a margin for edge labels.
        var margin = Vector2.Max(Vector2.Zero, (_view / 2 - new Vector2(25, 20)) / Extent);
        margin = Vector2.Min(new Vector2(0.5f), margin);
        Center = Vector2.Clamp(Center, margin, Vector2.One - margin);
    }

    public static bool Inside(Vector2 p) => p is { X: >= 0 and <= 1, Y: >= 0 and <= 1 };

    public static string Sector(Vector2 point)
    {
        var col = Math.Clamp((int)(point.X * 8), 0, 7);
        var row = Math.Clamp((int)(point.Y * 8), 0, 7);
        return $"{(char) ('A' + col)}{row + 1}";
    }
}

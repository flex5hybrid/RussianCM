using System.Numerics;
using Content.Client.CMU14.Interface;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.Lobby.UI;

/// <summary>
/// Zoom and frame the existing paper doll. Its scaled bounding box must not enlarge
/// the editor or shift the controls underneath when equipment changes.
/// </summary>
public sealed partial class CmuPersonnelPortrait : Control
{
    public bool CloseUp { get; private set; }

    public void Zoom(bool closeUp)
    {
        CloseUp = closeUp;
        InvalidateMeasure();
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        var sprite = (SpriteView) GetChild(0);
        // The head is about eight texels above the centre of a 32 px humanoid.
        var span = MathF.Min(availableSize.X, availableSize.Y);
        var scale = Math.Clamp(MathF.Floor(span / (CloseUp ? 14 : 32)), 1, CloseUp ? 22 : 10);
        if (sprite.Scale.X != scale)
            sprite.Scale = new Vector2(scale);
        sprite.Measure(availableSize);
        GetChild(1).Measure(availableSize);
        return Vector2.Zero;
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var sprite = (SpriteView) GetChild(0);
        var offset = CloseUp ? new Vector2(0, sprite.Scale.Y * 8) : Vector2.Zero;
        sprite.Arrange(UIBox2.FromDimensions(offset, finalSize));
        GetChild(1).Arrange(UIBox2.FromDimensions(Vector2.Zero, finalSize));
        return finalSize;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        handle.DrawRect(PixelSizeBox, CrtTerminalPalette.Void);
        var grid = CrtTerminalPalette.Line.WithAlpha(0.36f);
        var step = Math.Max(1, (int) (24 * UIScale));
        for (var x = PixelWidth / 2 % step; x < PixelWidth; x += step)
            handle.DrawLine(new Vector2(x, 0), new Vector2(x, PixelHeight), grid);
        for (var y = PixelHeight / 2 % step; y < PixelHeight; y += step)
            handle.DrawLine(new Vector2(0, y), new Vector2(PixelWidth, y), grid);
    }
}

/// <summary>Optical frame and one-shot archive readout above the native sprite.</summary>
public sealed partial class CmuPersonnelScan : Control
{
    private float _remaining;
    private float _strength;

    public void Reveal(float strength)
    {
        _strength = strength;
        _remaining = strength > 0 ? 1 : 0;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_remaining > 0)
            _remaining = Math.Max(0, _remaining - args.DeltaSeconds * 2.5f);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (PixelWidth < 32 || PixelHeight < 32)
            return;

        var accent = CrtTerminalPalette.Text;
        if (_remaining > 0)
        {
            var y = PixelHeight * (1 - _remaining);
            handle.DrawRect(new UIBox2(0, y, PixelWidth, PixelHeight), CrtTerminalPalette.Void.WithAlpha(0.84f * _strength));
            handle.DrawRect(new UIBox2(0, y - UIScale * 6, PixelWidth, y), accent.WithAlpha(0.16f * _strength));
            handle.DrawLine(new Vector2(0, y), new Vector2(PixelWidth, y), accent.WithAlpha(0.9f * _strength));
        }

        var mark = accent.WithAlpha(0.82f);
        var size = new Vector2(PixelWidth, PixelHeight);
        for (var i = 0; i < 4; i++)
        {
            var dir = new Vector2((i & 1) == 0 ? 1 : -1, i < 2 ? 1 : -1);
            var corner = (Vector2.One - dir) * size / 2 + dir * (7 * UIScale);
            handle.DrawLine(corner, corner + Vector2.UnitX * dir.X * 12 * UIScale, mark);
            handle.DrawLine(corner, corner + Vector2.UnitY * dir.Y * 12 * UIScale, mark);
        }

        for (var n = -8; n <= 8; n++)
        {
            var y = PixelHeight * (0.5f + n * 0.04f);
            var end = new Vector2(PixelWidth - 8 * UIScale, y);
            handle.DrawLine(end - new Vector2((n % 4 == 0 ? 9 : 4) * UIScale, 0), end, accent.WithAlpha(0.48f));
        }
    }
}

/// <summary>Visual slot identifier only. Never encode account or character data.</summary>
public sealed partial class CmuPersonnelCode : Control
{
    public int Slot { get; set; }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var ink = CrtTerminalPalette.TextDim.WithAlpha(0.8f);
        var bits = (uint) Slot + 1;
        for (var x = 0; x < PixelWidth;)
        {
            bits = unchecked(bits * 1664525 + 1013904223);
            var width = 1 + (int) (bits >> 30);
            handle.DrawRect(new UIBox2(x, 0, Math.Min(PixelWidth, x + width), PixelHeight), ink);
            x += width + 1 + (int) ((bits >> 27) & 3);
        }
    }
}

using System;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.CMU14.Replay;

/// <summary>Local Studio surfaces, independent of the selected in-game HUD theme.</summary>
internal sealed class CMUReplayStyle(Color fill, float radius = 4, Color? right = null) : StyleBox
{
    internal static readonly Color Ink = Color.FromHex("#090F1B");
    internal static readonly Color Panel = Color.FromHex("#142136");
    internal static readonly Color Button = Color.FromHex("#2E4665");
    internal static readonly Color Selected = Color.FromHex("#1478DA");
    internal static readonly Color Cyan = Color.FromHex("#67C3FF");
    internal static readonly Color Text = Color.FromHex("#F3F8FF");

    protected override void DoDraw(DrawingHandleScreen h, UIBox2 box, float uiScale)
    {
        RoundedRect(h, box, radius * uiScale, fill, right);
    }

    // Use the same screen-space fill for the corners, center and timeline caps.
    // Mixing primitive lines/fans and textured UI rectangles changes the gamma in Clyde.
    internal static void RoundedRect(DrawingHandleScreen h, UIBox2 box, float radius, Color color, Color? end = null)
    {
        var x = MathF.Round(box.Left);
        var y = MathF.Round(box.Top);
        var right = MathF.Round(box.Right);
        var bottom = MathF.Round(box.Bottom);
        var r = (int) Math.Min(MathF.Round(radius), Math.Min(right - x, bottom - y) * 0.5f);
        if (right <= x || bottom <= y)
            return;
        var last = end ?? color;
        if (bottom - y > 2 * r)
        {
            h.DrawRect(new UIBox2(x, y + r, x + r, bottom - r), color);
            h.DrawRect(new UIBox2(right - r, y + r, right, bottom - r), last);
        }
        for (var i = 0; i < r; i++)
        {
            var d = r - i - 0.5f;
            var inset = r - MathF.Round(MathF.Sqrt(r * r - d * d));
            if (inset >= r)
                continue;
            h.DrawRect(new UIBox2(x + inset, y + i, x + r, y + i + 1), color);
            h.DrawRect(new UIBox2(x + inset, bottom - i - 1, x + r, bottom - i), color);
            h.DrawRect(new UIBox2(right - r, y + i, right - inset, y + i + 1), last);
            h.DrawRect(new UIBox2(right - r, bottom - i - 1, right - inset, bottom - i), last);
        }

        if (end == null)
        {
            h.DrawRect(new UIBox2(x + r, y, right - r, bottom), color);
            return;
        }
        for (var i = 0; i < 48; i++)
        {
            var step = (right - x - 2 * r) / 48;
            var start = x + r + MathF.Round(i * step);
            var stop = x + r + MathF.Round((i + 1) * step);
            h.DrawRect(new UIBox2(start, y, stop, bottom), Color.InterpolateBetween(color, last, i / 47f));
        }
    }
}

internal sealed class CMUReplayHeaderButton : BaseButton
{
    public bool Expand;
    public bool Maximized;

    protected override void Draw(DrawingHandleScreen handle)
    {
        var color = DrawMode == DrawModeEnum.Normal ? Color.FromHex("#6483A6") : CMUReplayStyle.Text;
        var unit = Math.Min(PixelWidth, PixelHeight) / 24f;
        var thickness = MathF.Max(2, MathF.Round(2 * unit));
        var low = MathF.Round(3 * unit);
        var high = PixelWidth - low - thickness;
        for (var x = low; x <= high; x++)
        {
            handle.DrawRect(UIBox2.FromDimensions(x, low + high - x, thickness, thickness), color);
            if (!Expand)
                handle.DrawRect(UIBox2.FromDimensions(x, x, thickness, thickness), color);
        }
        if (!Expand)
            return;
        var length = MathF.Round(12 * unit);
        var far = high + thickness - length;
        handle.DrawRect(UIBox2.FromDimensions(Maximized ? low : far, Maximized ? high : low, length, thickness), color);
        handle.DrawRect(UIBox2.FromDimensions(Maximized ? low : high, Maximized ? far : low, thickness, length), color);
    }
}
